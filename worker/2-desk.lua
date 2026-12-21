-- Installed in the PC profile only. Commands arrive via the launcher's pipe.
-- Never log a login challenge, OTP, credentials or server reply to disk.
if os.getenv("LEAF_DESK_WEB") ~= "2" then return end
local ffi = require("ffi")
require("ffi/posix_h")
local ui = require("ui/uimanager")
local loader = require("pluginloader")
local json = require("rapidjson")
local home = assert(os.getenv("KO_HOME")) .. "/"
local delivery=dofile(home.."leaf-delivery.lua")
local preparing, results, routes
local p, qr, batch, shelf, refresh_due, initialized
local state = {phase="starting", ack=0, note="", error="", jobs={}, active=false}
local previous, serial, quitting = nil, 0, false

local function emit()
    local data = json.encode(state)
    if previous == data then return end
    io.stdout:write("\nLEAF2\t",data,"\n")
    io.stdout:flush()
    previous = data
end

local function logged()
    return p.settings:is_cookie_configured() and p.settings:is_api_configured()
end

local function snapshot(books)
    local entries, by_id = {}, {}
    for _, b in ipairs(books or {}) do
        local id = tostring(b.book_id or b.bookId or "")
        if #id <= 100 and id:match("^[A-Za-z0-9_%-]+$") and not id:match("^MP_WXS_") and not by_id[id] then
            by_id[id] = b
            entries[#entries+1] = {id=id, title=tostring(b.title or id), author=tostring(b.author or "")}
        end
    end
    local tmp = home .. "shelf.json.webtmp"
    local out = assert(io.open(tmp,"wb"))
    assert(out:write(json.encode({books=entries})))
    assert(out:close())
    assert(os.rename(tmp, home .. "shelf.json"))
    shelf = by_id
    state.shelfVersion = (state.shelfVersion or 0)+1
end

local function refresh()
    refresh_due = false
    if not logged() then state.phase="login"; return end
    state.note, state.error = "refreshing", ""
    emit()
    local ok, result = pcall(p.client.get_shelf, p.client)
    if ok and type(result)=="table" and type(result.books)=="table" then
        snapshot(result.books)
        pcall(p.library_db.cacheShelf, p.library_db, result.books)
    else
        state.error = "shelf"
    end
    state.note = ""
    emit()
end

local function clearChallenge()
    state.qr, state.expires, state.otp = nil,nil,nil
end

local function authError(code)
    if qr then qr:cancel() end
    clearChallenge()
    state.phase = logged() and "ready" or "login"
    state.note, state.error = "",code
    emit()
end

-- Use the plugin's own QR generation, login state machine and credential store.
-- The HTML view receives only the black/white grid, never a session or API key.
local function loginController()
    local host = {}
    function host:isNetworkOnline() return p:isNetworkOnline() end
    function host:showOffline() authError("offline") end
    function host:showBusy() end
    function host:closeBusy() end
    function host:refreshUI() end
    function host:showTransientInfo() end
    function host:onWeReadAccountChanged()
        p:onWeReadAccountChanged()
        state.jobs, state.batchId = {}, nil
        snapshot({})
    end
    function host:refreshLoginMenu()
        clearChallenge()
        state.phase, state.note, state.error = "ready","",""
        refresh_due=true
        emit()
    end
    function host:showInfo(message)
        if state.phase~="auth" then return end
        local msg=tostring(message)
        local code="login"
        if msg:find("Skill",1,true) or msg:find("API Key",1,true) then code="skill"
        elseif msg:find("过期",1,true) or msg:find("expired",1,true) then code="expired" end
        authError(code)
    end
    function host:runOnlineTask(_,fn)
        ui:scheduleIn(0.05,function()
            if state.phase=="auth" and not pcall(fn) then authError("login") end
        end)
        return true
    end
    local q=require("weread.lib.qr_login"):new(host,p.client,p.settings)
    local show, close = q._show_qr, q._close_qr_dialog
    function q:_show_qr(uid,generation)
        show(self,uid,generation)
        local ok, matrix=require("ffi/qrencode").qrcode(assert(self.qr_dialog.text))
        assert(ok and #matrix>0)
        local lines={}
        for y=1,#matrix do
            local row={}
            for x=1,#matrix do row[x]=matrix[x][y]<0 and "0" or "1" end
            lines[y]=table.concat(row)
        end
        state.qr, state.note, state.expires=lines,"scan",self.started_at+300
        emit()
    end
    function q:_close_qr_dialog(programmatic)
        close(self,programmatic)
        if state.qr then state.note="confirming" end
        clearChallenge()
        self.verify=nil
    end
    function q:_show_otp(uid,generation,message)
        clearChallenge()
        state.note, state.otp, state.error="code",true,message and "code" or ""
        self.verify=function(otp)
            if generation~=self.generation then return end
            self.verify=nil
            state.otp, state.note, state.error=nil,"confirming",""
            emit()
            self:_poll(uid,generation,otp)
        end
        emit()
    end
    return q
end

local function progress(b)
    local jobs={}
    for _,entry in ipairs(results or {}) do jobs[#jobs+1]=entry end
    for i,j in ipairs(b.jobs) do
        local st = j.result or (j.pid and "running" or "waiting")
        if b.stopping and not j.pid and not j.result then st="stopped" end
        if j.pid and not j.leafStart then j.leafStart=os.time() end
        if j.result and not j.leafEnd then j.leafEnd=os.time() end
        jobs[#jobs+1]={id=j.id,status=st,current=j.current or 0,total=j.total or 0,
            route=routes[j.id],metrics=delivery.stats(j),seconds=j.leafStart and ((j.leafEnd or os.time())-j.leafStart)}
    end
    state.jobs=jobs
    state.active=not b.finished
    state.note=not b.finished and (b.stopping and "stopping" or "working") or "complete"
    if b.ui_failed then state.error="batch" end
    if b.finished then batch=nil;delivery.finish(b.jobs) end
    emit()
end

local function startOriginal(ctx)
    preparing=nil
    state.jobs=results
    if #ctx.books==0 then
        state.active,state.note=false,"complete"
        emit();return
    end
    delivery.begin(p,ctx.fast)
    batch=require("weread.lib.batch").start(p,ctx.books,ctx.notes,progress,progress)
    if not batch then
        for _,b in ipairs(ctx.books) do
            results[#results+1]={id=tostring(b.book_id or b.bookId),status="worker"}
        end
        state.active,state.note,state.error=false,"","offline"
    end
    emit()
end

-- Send only bibliographic data to the desktop resolver over our private pipe.
-- Only shelf titles with a local catalogue hit need a detailed edition lookup.
local function bibliographic(ctx,id)
    local info=p.client:get_book_info(id)
    local toc=p.client:gateway("/book/chapterinfo",{bookId=id})
    assert(type(info)=="table" and type(toc)=="table" and type(toc.chapters)=="table")
    if info.bookId then assert(tostring(info.bookId)==id) end
    if toc.bookId then assert(tostring(toc.bookId)==id) end
    local titles={}
    for i,ch in ipairs(toc.chapters) do
        assert(i<=15000 and type(ch.title)=="string" and #ch.title<2000)
        titles[i]=ch.title
    end
    assert(#titles>0)
    assert(not info.publisher or type(info.publisher)=="string")
    assert(not info.translator or type(info.translator)=="string")
    local row={seq=ctx.seq,id=id,title=info.title or shelf[id].title,author=info.author or shelf[id].author,
        isbn=tostring(info.isbn or ""),translator=info.translator or "",publisher=info.publisher or "",chapters=titles}
    local line=json.encode(row)
    assert(#line<5000000)
    io.stdout:write("\nLEAF3\t",line,"\n")
    io.stdout:flush()
end
local function advance(ctx,result)
    local id=ctx.ids[ctx.index]
    if not id then return startOriginal(ctx) end
    if result=="personal" or result=="gutenberg" or result=="existing" then
        local item={id=id,status="ok",current=1,total=1,route=result,seconds=os.time()-ctx.start}
        results[#results+1]=item
        state.jobs[ctx.index]=item
    else
        routes[id]=result
        ctx.books[#ctx.books+1]=shelf[id]
        state.jobs[ctx.index].status="waiting"
        state.jobs[ctx.index].route=result
    end
    ctx.index=ctx.index+1
    ctx.waiting=nil
    emit()
end
local function prepare()
    local ctx=preparing
    if ctx.waiting then
        if os.time()-ctx.start>180 then advance(ctx,"unavailable") end
        return
    end
    local id=ctx.ids[ctx.index]
    if not id then return startOriginal(ctx) end
    ctx.start,ctx.waiting=os.time(),id
    state.jobs[ctx.index].status="checking"
    emit()
    if not pcall(bibliographic,ctx,id) then advance(ctx,"metadata") end
end
local function download(cmd)
    if not logged() then state.error="signin";return end
    local hits={}
    for _,id in ipairs(type(cmd.probe)=="table" and cmd.probe or {}) do hits[id]=true end
    local ctx={seq=cmd.seq,ids={},books={},index=1,notes=cmd.notes==true,fast=cmd.fast~=false}
    local waiting={}
    for _,id in ipairs(cmd.ids or {}) do
        if not shelf[id] then state.error="unknown";return end
        if hits[id] then ctx.ids[#ctx.ids+1]=id
        else
            ctx.books[#ctx.books+1]=shelf[id]
            waiting[#waiting+1]=id
        end
    end
    serial=serial+1
    results,routes={},{}
    state.batchId,state.jobs,state.active,state.note=serial,{},true,"preparing"
    for _,id in ipairs(ctx.ids) do state.jobs[#state.jobs+1]={id=id,status="waiting"} end
    for _,id in ipairs(waiting) do
        routes[id]=ctx.notes and "notes" or (ctx.fast and "missing" or "original")
        state.jobs[#state.jobs+1]={id=id,status="waiting",route=routes[id]}
    end
    preparing=ctx
    emit()
end

local function handle(cmd)
    if type(cmd)~="table" or type(cmd.seq)~="number" then return end
    if cmd.action=="source" then
        if preparing and cmd.seq==preparing.seq and preparing.waiting==cmd.id then advance(preparing,cmd.result) end
        return
    end
    state.ack=cmd.seq
    local action=cmd.action
    state.error=""
    if preparing then
        if action=="stop" then
            for _,j in ipairs(state.jobs) do if j.status~="ok" then j.status="stopped" end end
            preparing=nil;state.active,state.note=false,"complete"
        end
        return
    end
    if action=="stop" and batch then
        batch:stop()
        progress(batch)
        return
    end
    if batch or p.downloader._active_job then state.error="busy";return end
    if action=="quit" then
        qr:cancel()
        clearChallenge()
        state.phase="closing"
        emit()
        quitting=true
        ui:quit()
    elseif action=="cancel" then
        authError("")
    elseif action=="login" then
        qr:cancel()
        clearChallenge()
        state.phase,state.note="auth","getting"
        emit()
        qr:start()
    elseif action=="verify" and qr.verify and type(cmd.code)=="string" and cmd.code:match("^%d%d%d%d$") then
        qr.verify(cmd.code)
    elseif state.phase=="auth" then
        state.error="busy"
    elseif action=="refresh" then
        refresh()
    elseif action=="download" then
        download(cmd)
    end
end

local pollfd=ffi.new("struct pollfd[1]")
pollfd[0].fd=0
pollfd[0].events=ffi.C.POLLIN
local buffer=ffi.new("char[8192]")
local input, eof="",false
local function tick()
    if not initialized then
        p=loader.loaded_plugins and loader:getPluginInstance("weread")
        if not p then state.phase="missing";emit();return end
        qr=loginController()
        state.phase=logged() and "ready" or "login"
        local cached=logged() and p.library_db:getShelf() or {}
        snapshot(cached)
        refresh_due=logged() and not next(shelf)
        initialized=true
        emit()
    end
    if not eof and ffi.C.poll(pollfd,1,0)>0 then
        local size=tonumber(ffi.C.read(0,buffer,8192))
        if size==0 then eof=true
        elseif size>0 then input=input..ffi.string(buffer,size) end
    end
    if #input>262144 then input="";state.error="command" end
    local idx=input:find("\n",1,true)
    if idx then
        local line=input:sub(1,idx-1)
        input=input:sub(idx+1)
        handle(json.decode(line))
    elseif preparing and not eof then
        prepare()
    elseif eof and not batch then
        qr:cancel()
        quitting=true
        ui:quit()
    elseif refresh_due and not batch and state.phase=="ready" then
        refresh()
    elseif state.otp and os.time()-(qr.started_at or 0)>300 then
        authError("expired")
    end
    emit()
end
local function poll()
    local ok=pcall(tick)
    if not ok then
        state.error="command"
        if not batch then state.note="";state.active=false;preparing=nil end
        pcall(emit)
    end
    if not quitting then ui:scheduleIn(0.20,poll) end
end
ui:scheduleIn(0.5,poll)
