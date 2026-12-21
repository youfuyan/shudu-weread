local home = assert(os.getenv("KO_HOME"))
local UI = require("ui/uimanager")
local Device = require("device")
local Batch = require("weread.lib.batch")
local Downloader = require("weread.lib.downloader")
local Content = require("weread.lib.content")
local BookStore = require("weread.lib.book_store")
local _ = require("weread.lib.i18n").tr
local lfs = require("libs/libkoreader-lfs")
local socket = require("socket")
local ffi = require("ffi")

local function read(path)
    local f=assert(io.open(path,"rb"))
    local v=f:read("*a"); f:close(); return v
end
local function write(path,value)
    local f=assert(io.open(path,"wb")); assert(f:write(value)); f:close()
end
local function shot(name)
    UI:forceRePaint()
    assert(Device.screen.bb:writeToFile(home .. "/" .. name .. ".png", "png"))
end
local function pump(until_true)
    local deadline = socket.gettime()+18
    repeat
        UI:_checkTasks()
        UI:forceRePaint()
        if until_true() then return end
        assert(socket.gettime()<deadline,"test timed out")
        socket.sleep(0.025)
    until false
end
local function click(id)
    local d = UI:getTopmostVisibleWidget()
    local b = assert(d:getButtonById(id),id)
    b.callback()
    UI:forceRePaint()
end
local function find(widget,label)
    if widget.text == label and widget.callback then return widget end
    for _, sub in ipairs(widget) do
        local b=find(sub,label)
        if b then return b end
    end
end
local function clickText(widget,label)
    local b=assert(find(widget,_(label)),label)
    b.callback()
    UI:forceRePaint()
end

return function(p)
    local s=p.settings
    local root=s.cache_dir
    local function dir(id) return root.."/"..id end
    -- Block every real network call. These are original tiny sample texts.
    local function offline() error("unexpected real HTTP request") end
    local http = require("socket.http")
    local request = http.request
    http.request=function(opts)
        if type(opts)=="table" and opts.url:match("^http://127%.0%.0%.1:%d+/[AB]$") then
            return request(opts)
        end
        return offline()
    end
    -- The server deliberately withholds the first response until the other
    -- book has an outstanding HTTP request. A serial queue cannot pass.
    local server=assert(socket.bind("127.0.0.1",0))
    local _,port=server:getsockname()
    server:settimeout(0)
    local outstanding={}
    local function gate()
        local peer=server:accept()
        if peer then
            peer:settimeout(0.5)
            local line=assert(peer:receive("*l"))
            local id=assert(line:match("^GET /([AB]) "))
            while assert(peer:receive("*l"))~="" do end
            outstanding[id]=peer
        end
        if outstanding.A and outstanding.B then
            for _,conn in pairs(outstanding) do
                assert(conn:send("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: 2\r\n\r\nok"))
                conn:close()
            end
            server:close()
        else
            UI:scheduleIn(0.02,gate)
        end
    end
    local account = "test"
    local db={}
    p.library_db={accountKey=function() return account end,
        putChapters=function(_,id,ch) db[id]=ch end}
    s:set("cache",{download_book_images=false})
    s.is_cookie_configured=function() return true end
    p.isNetworkOnline=function() return true end
    p.showInfo=function(self,msg) error(msg) end
    p.showTransientInfo=function(self,msg) self.notice=msg end
    local chapterList={{chapterUid=1,title="开篇"},{chapterUid=2,title="午后"},{chapterUid=3,title="归程"}}
    local fail=true
    Content.ensure_reader_state=function(_,book)
        if book.book_id=="bad" then error("unavailable") end
    end
    Content.fetch_catalog=function(_,b)
        if b.book_id=="empty" then return {} end
        if b.book_id=="crash" then ffi.C._exit(3) end
        return chapterList
    end
    Content.fetch_single_chapter_source=function(client,settings,b,ch)
        local id=b.book_id
        if ch.chapterUid==1 then
            write(home.."/"..id..".start",string.format("%d %.6f",tonumber(ffi.C.getpid()),socket.gettime()))
            if id=="A" or id=="B" then
                local response=client:request{url="http://127.0.0.1:"..port.."/"..id,timeout=4}
                assert(response=="ok")
            end
        end
        if id~="single" then socket.sleep(0.22) end
        if id=="C" and ch.chapterUid==2 and fail then error("test missing chapter") end
        if ch.chapterUid==3 then write(home.."/"..id..".end",string.format("%.6f",socket.gettime())) end
        return "<p>一只小船驶过山谷。"..id.." / "..ch.chapterUid.."</p>"
    end
    p.client.get_chapter_underlines=function() return true, {underlines={}} end
    local d=Downloader:new{client=p.client,settings=s,
        show_info=function(msg) error(msg) end,
        show_transient=function(msg) p.notice=msg end,
        refresh_shelf=function() p:refreshShelfCacheIndicators() end,
        refresh_ui=function() p:refreshUI() end,
        require_login=function(...) return p:requireLogin(...) end,
        run_online_task=function(...) return p:runOnlineTask(...) end,
        safe_callback=function(...) return p:safeCallback(...) end,
    }
    p.downloader=d
    local before=UI._prevent_standby_count
    local function idle()
        assert(not d._active_job and (d._standby_ref or 0)==0 and UI._prevent_standby_count==before)
    end
    local shelf={
        {bookId="A",title="山间来信",author="离线样书"},
        {bookId="B",title="海边的灯塔",author="离线样书"},
        {bookId="C",title="春日笔记",author="离线样书"},
        {bookId="D",title="夜航",author="离线样书"},
        {bookId="E",title="林中小路",author="离线样书"},
        {bookId="MP_WXS_101",title="示例公众号"},
    }
    for i=1,16 do shelf[#shelf+1]={bookId="X"..i,title="旅行札记 "..i} end
    local oldChapter=dir("B").."/one.epub"
    local existing=dir("E").."/old.epub"
    s:set("books",{B={book_id="B", progress=71,chapter_offset=902,cached_file=oldChapter,cached_chapters={["1"]=oldChapter}},
        E={book_id="E",cached_full_book=existing,progress=62}})
    s:flush()
    write(oldChapter,"chapter sentinel")
    write(existing,"old full sentinel")
    write(dir("B").."/thoughts.db","thought sentinel")
    local state=read(dir("B").."/reading_state.json")
    local oldMeta=read(dir("E").."/metadata.json")
    for i, book in ipairs(shelf) do book.readUpdateTime=1796800000-86400*i end
    p:applyShelfSnapshot(shelf)
    p:showShelfView("books")
    shot("shelf")
    local v=p.shelf_view
    assert(v.on_batch_mode and not v.selection)
    v.scroll:scrollToRatio(nil,0.8)
    local savedOffset=v.scroll:getScrolledOffset().y
    assert(savedOffset > 0)
    clickText(v,"Multi-select")
    v=p.shelf_view
    assert(v.selection and not v.download_button.enabled and v.complete.E and not v.complete.B)
    assert(v.scroll:getScrolledOffset().y==savedOffset)
    clickText(v,"Select all")
    assert(v.selection.X16 and v.selection.B and not v.selection.E)
    clickText(v,"Clear")
    assert(not next(v.selection) and not v.download_button.enabled)
    v.scroll:scrollToRatio(nil,0)
    UI:forceRePaint()
    for i=1,4 do v.select_rows[i]:onTapShelfRow() end
    assert(v.selection.A and v.selection.B and v.selection.C and v.selection.D)
    shot("selected")
    v.download_button.callback()
    shot("confirmation")
    click("batch_cancel")
    assert(UI:getTopmostVisibleWidget()==v and d._active_job==nil)
    print("PASS shelf multi-select, scrolling, select all, clear, partial/full, cancel confirmation")
    v.download_button.callback()
    UI:scheduleIn(0.02,gate)
    click("batch_text")
    local batch=assert(d._active_job)
    pump(function() return #batch.running==2 or batch.finished end)
    assert(#batch.running==2 and batch.next_index==3)
    assert(not d:start({book_id="other"},chapterList,"full",{}) and d._active_job==batch)
    assert(not Batch.start(p,shelf,false,function()end,function()end))
    assert(not batch.stopping)
    pump(function()
        return (UI:getTopmostVisibleWidget().title or ""):match("%d/3") or batch.finished
    end)
    shot("active")
    pump(function() return batch.finished end)
    idle()
    shot("results")
    for _,job in ipairs(batch.jobs) do print("Result",job.id,job.result,job.current,job.total) end
    assert(#batch.selected==3 and #batch.failed==1 and batch.failed[1].id=="C" and batch.failed[1].result=="chapter")
    local function timing(id)
        local pid,t=read(home.."/"..id..".start"):match("^(%d+) ([%d.]+)$")
        return pid,tonumber(t),tonumber(read(home.."/"..id..".end"))
    end
    local pa,a,az=timing("A")
    local pb,b,bz=timing("B")
    local overlap=math.min(az,bz)-math.max(a,b)
    assert(pa~=pb and overlap>0.25 and tonumber(pa)~=tonumber(ffi.C.getpid()))
    assert(outstanding.A and outstanding.B)
    print("PASS two simultaneous HTTP requests against the loopback barrier")
    print(string.format("PASS real processes %s and %s; overlapping chapter work %.3fs",pa,pb,overlap))
    local rec=s:get("books")
    for _,id in ipairs({"A","B","D"}) do
        local path=assert(p:getFullBookCachePath(rec[id]))
        assert(read(path):sub(1,2)=="PK" and #db[id]==3)
        assert(#Content.load_catalog_cache(p.client,s,rec[id])==3)
    end
    assert(not rec.C and not lfs.attributes(dir("C").."/catalog.json"))
    assert(read(dir("B").."/reading_state.json")==state and rec.B.progress==71 and rec.B.cached_chapters["1"]==oldChapter)
    assert(read(oldChapter)=="chapter sentinel" and read(existing)=="old full sentinel" and read(dir("E").."/metadata.json")==oldMeta)
    assert(read(dir("B").."/thoughts.db")=="thought sentinel")
    print("PASS protected existing books, chapters, progress, thoughts; no partial publish; next books completed")
    fail=false
    click("batch_retry")
    click("batch_notes")
    local retry=assert(d._active_job)
    assert(retry.total==1 and retry.jobs[1].id=="C" and retry.annotations)
    pump(function() return retry.finished end)
    idle()
    assert(#retry.selected==1 and lfs.attributes(dir("C").."/thoughts.db"))
    click("batch_close")
    assert(p.shelf_view.books[3]._cached)
    print("PASS retry only failed book, notes enabled")
    dofile(os.getenv("MULTI_ROOT").."/tests/edge.lua")(p,shelf,chapterList,pump,idle,click,function() account="other" end)
end
