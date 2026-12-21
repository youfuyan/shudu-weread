local UI = require("ui/uimanager")
local Batch = require("weread.lib.batch")
local Content = require("weread.lib.content")
local lfs = require("libs/libkoreader-lfs")
local home=assert(os.getenv("KO_HOME"))
return function(p,shelf,chapters,pump,idle,click,changeAccount)
    local d,s=p.downloader,p.settings
    local function nothing() end
    local function run(ids,notes)
        local books={}
        for _,id in ipairs(ids) do books[#books+1]={book_id=id,title="Sample "..id} end
        local called=0
        local b=assert(Batch.start(p,books,notes or false,nothing,function() called=called+1 end))
        pump(function() return b.finished end)
        assert(called==1 and #b.running==0 and not b.ui_failed)
        idle()
        return b
    end
    -- Original single-book path including its progress widget and callbacks.
    local called=0
    local function completed(ok,value)
        assert(ok and lfs.attributes(value,"mode")=="file")
        called=called+1
    end
    local single={book_id="single",title="单本测试"}
    assert(d:start(single,chapters,"full",{silent_completion=true,on_complete=completed}))
    local original=d._active_job
    assert(not Batch.start(p,shelf,false,nothing,nothing))
    assert(d._active_job==original and not original.cancelled)
    pump(function() return d._active_job==nil end)
    idle()
    assert(called==1 and p:getFullBookCachePath(s:get("books").single))
    local path=s:get("books").single.cached_full_book
    assert(d:start(single,{chapters[2]},"chapter",{single_chapter=true,silent_completion=true,on_complete=completed}))
    pump(function() return d._active_job==nil end)
    idle()
    assert(called==2 and s:get("books").single.cached_chapters["2"] and s:get("books").single.cached_full_book==path)
    for _,key in ipairs({"_active_job","_pending_start","_scheduled_start"}) do
        local marker={prefetch=true,options={prefetch=true}}
        d[key]=marker
        assert(not Batch.start(p,shelf,false,nothing,nothing))
        assert(d[key]==marker and not marker.cancelled)
        d[key]=nil
    end
    print("PASS stock full and chapter downloads, in-flight single and prefetch guards")
    -- No interaction with any real account or network.
    p.isNetworkOnline=function() return false end
    p.showOffline=function(self) self.offline=true end
    assert(not Batch.start(p,shelf,false,nothing,nothing) and p.offline)
    p.isNetworkOnline=function() return true end
    local login=p.requireLogin
    p.requireLogin=function() return false end
    assert(not Batch.start(p,shelf,false,nothing,nothing))
    p.requireLogin=login
    idle()
    local b=run({"E","E","A","MP_WXS_101","..","bad","empty","crash","after"})
    assert(b.total==6 and b.skipped==2 and #b.selected==1 and b.selected[1]=="after")
    assert(#b.failed==3 and b.jobs[5].result=="worker")
    print("PASS deduplication, existing books, blocked IDs, offline and login, catalog errors, worker exit, queue drain")
    local order = { {book_id="stopA"}, {book_id="stopB"}, {book_id="stopC"} }
    local active=assert(Batch.start(p,order,false,nothing,nothing))
    pump(function() return #active.running==2 end)
    active:stop()
    active:stop()
    pump(function() return active.finished end)
    idle()
    assert(active.stopped==3 and #active.selected==0 and #active.failed==0)
    assert(not s:get("books").stopA and not lfs.attributes(home.."/stopC.start"))
    local after=run({"later"})
    assert(#after.selected==1)
    print("PASS cooperative stop affects only the new batch and releases standby")
    local uierror=assert(Batch.start(p,{{book_id="err_ui"}},false,
        function(job) if #job.running>0 then error("intentional UI fault") end end,nothing))
    pump(function() return uierror.finished end)
    assert(uierror.ui_failed)
    idle()
    local old=Content.save_book_epub
    Content.save_book_epub=function() error("simulated disk full") end
    b=run({"noDisk"})
    assert(b.failed[1].result=="storage" and not s:get("books").noDisk)
    Content.save_book_epub=old
    local f=assert(io.open(s.cache_dir.."/noDisk/catalog.json","wb")); f:write("broken"); f:close()
    b=run({"noDisk"})
    assert(b.failed[1].result=="catalog")
    f=assert(io.open(s.cache_dir.."/noDisk/catalog.json","rb")); assert(f:read("*a")=="broken"); f:close()
    print("PASS standby after UI fault, simulated save failure and preservation of invalid catalog")
    local rename = os.rename
    local target = s.cache_dir.."/rollback"
    os.rename = function(from,to)
        if to == target.."/metadata.json" then return nil,"simulated rename error" end
        return rename(from,to)
    end
    local roll = run({"rollback"},true)
    os.rename = rename
    assert(roll.failed[1].result=="storage" and not s:get("books").rollback)
    for name in lfs.dir(target) do assert(name=="." or name=="..",name) end
    local retry = run({"rollback"})
    assert(#retry.selected==1)
    print("PASS failed final rename rolls back only staged files and retry succeeds")
    -- Cross-search selections survive. Account/public and custom pickers keep
    -- their old tap callback and never expose the batch actions.
    local opt={selection={A=shelf[1],X2=shelf[8]}}
    p:showShelfView("books","旅行札记 3",p.shelf_view,opt)
    UI:forceRePaint()
    local v=p.shelf_view
    assert(#v.select_rows==1 and v.selection.X2)
    v.select_rows[1]:onTapShelfRow()
    assert(v.selection.X2 and v.selection.X3)
    p:showShelfView("books",nil,v,opt)
    UI:forceRePaint()
    assert(p.shelf_view.selection.X3 and p.shelf_view.selection.X2 and not p.shelf_view.selection.A)
    p.shelf_view.on_switch("public_account")
    UI:forceRePaint()
    assert(not p.shelf_view.on_batch_mode and not p.shelf_view.selection)
    local selected
    p:showShelfView("books",nil,p.shelf_view,{on_select=function(book) selected=book end})
    UI:forceRePaint()
    assert(not p.shelf_view.on_batch_mode)
    p.shelf_view.on_select(shelf[1],"books")
    assert(selected==shelf[1])
    print("PASS cross-search selection, public account and custom shelf isolation")
    local guard=assert(Batch.start(p,order,false,nothing,nothing))
    pump(function() return #guard.running==2 end)
    changeAccount()
    pump(function() return guard.finished end)
    idle()
    assert(guard.stopped==3 and #guard.selected==0)
    for name in lfs.dir(s.cache_dir) do
        if name~="." and name~=".." then
            for leaf in lfs.dir(s.cache_dir.."/"..name) do
                assert(not leaf:find("^%.wr%-batch%-"),leaf)
            end
        end
    end
    print("PASS account switch, no stale staging dirs, idle standby and job state")
    print("ALL PASS")
end
