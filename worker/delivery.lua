-- PC-only, one libcurl handle per forked download. The plugin continues to
-- own request construction, login, response handling and all book operations.
local ffi=require("ffi")
local http=require("socket.http")
local socket=require("socket")
local json=require("rapidjson")
local stock=http.request
local parent=tonumber(ffi.C.getpid())
local M={}
local stamp,enabled,installed,metrics,handle,lib,callbacks,active
local function loadCurl()
    ffi.cdef[[
        void *curl_easy_init(void);
        void curl_easy_reset(void *);
        int curl_easy_setopt(void *, int, ...);
        int curl_easy_getinfo(void *, int, ...);
        int curl_easy_perform(void *);
        void curl_easy_cleanup(void *);
        struct curl_slist *curl_slist_append(struct curl_slist *, const char *);
        void curl_slist_free_all(struct curl_slist *);
    ]]
    lib=ffi.load("libcurl.so.4")
    handle=ffi.gc(assert(lib.curl_easy_init()),lib.curl_easy_cleanup)
    local signature="size_t(*)(const char *,size_t,size_t,void *)"
    local function buffer(which,limit)
        return ffi.cast(signature,function(data,size,count)
            local n=tonumber(size*count)
            if not active or n>limit-active[which].size then return 0 end
            local target=active[which]
            target.size=target.size+n
            target[#target+1]=ffi.string(data,n)
            return n
        end)
    end
    callbacks={body=buffer("body",32*1024*1024),headers=buffer("headers",256*1024)}
end
local function set(opt,arg)assert(lib.curl_easy_setopt(handle,opt,arg)==0)end
local function num(opt,value)set(opt,ffi.cast("long",value))end
local function info(key)
    local v=ffi.new("long[1]")
    assert(lib.curl_easy_getinfo(handle,key,v)==0)
    return tonumber(v[0])
end
local function request(req)
    -- libcurl keeps the transport pool across resets, but drops request options.
    lib.curl_easy_reset(handle)
    active={body={size=0},headers={size=0}}
    local list,body
    local function perform()
        set(10002,req.url) -- URL
        set(10102,"") -- ACCEPT_ENCODING, allow built-in decoders
        num(99,1);num(78,12);num(13,35) -- NOSIGNAL, CONNECTTIMEOUT, TIMEOUT
        num(64,1);num(81,2);num(52,0) -- verify peer + hostname, no automatic redirects
        set(20011,callbacks.body);set(20079,callbacks.headers)
        for k,v in pairs(req.headers or {}) do
            assert(not (k..tostring(v)):find("[\r\n%z]"))
            list=assert(lib.curl_slist_append(list,k..": "..tostring(v)))
        end
        if list~=nil then set(10023,list) end
        if req.method=="POST" then
            local chunks={}
            while true do
                local chunk,err=req.source()
                assert(not err)
                if not chunk then break end
                chunks[#chunks+1]=chunk
            end
            body=table.concat(chunks)
            num(60,#body);set(10165,body) -- POSTFIELDSIZE + COPYPOSTFIELDS
        end
        local code=lib.curl_easy_perform(handle)
        if code~=0 then error("HTTPS transport error "..tostring(code)) end
        local status=info(0x200002)
        local reuse=info(0x20001a)==0
        local headers,line={},nil
        for h in table.concat(active.headers):gmatch("[^\r\n]+") do
            if h:match("^HTTP/") then headers={};line=h
            else
                local k,v=h:match("^([^:]+):%s*(.*)$")
                if k then
                    k=k:lower()
                    headers[k]=headers[k] and headers[k]..", "..v or v
                end
            end
        end
        assert(req.sink(table.concat(active.body)));assert(req.sink(nil))
        return 1,status,headers,line,reuse
    end
    -- A LuaJIT trace must never span a libcurl -> Lua callback.
    jit.off(perform,true)
    local ok,a,b,c,d,e=pcall(perform)
    if list~=nil then lib.curl_slist_free_all(list) end
    active=nil
    if not ok then error(a) end
    return a,b,c,d,e
end
jit.off(request,true)
local function transport(req,...)
    if not metrics or type(req)~="table" then return stock(req,...) end
    local when=socket.gettime()
    local url=req.url or ""
    local trusted=url:match("^https://weread%.qq%.com/") and not req.create and req.redirect==false
        and req.sink and (req.method=="GET" or (req.method=="POST" and req.source))
    local a,b,c,d,reused
    if enabled and trusted then
        a,b,c,d,reused=request(req)
    else
        a,b,c,d=stock(req,...)
    end
    local elapsed=math.floor((socket.gettime()-when)*1000+0.5)
    metrics.calls=metrics.calls+1
    metrics.network=metrics.network+elapsed
    if reused then metrics.reused=metrics.reused+1 end
    local key=url:find("/web/reader/",1,true) and "page" or (url:find("/web/book/chapter/",1,true) and "text" or "other")
    metrics[key]=metrics[key]+elapsed
    return a,b,c,d
end
local function path(id)return stamp..id..".json" end
local function persist()
    local f=io.open(path(metrics.id)..".part","wb")
    if not f then return end
    f:write(json.encode(metrics));f:close()
    os.rename(path(metrics.id)..".part",path(metrics.id))
end
local function worker(id)
    if metrics or parent==tonumber(ffi.C.getpid()) or not id:match("^[%w_-]+$") then return end
    if enabled then enabled=pcall(loadCurl) end
    metrics={id=id,network=0,calls=0,reused=0,pack=0,page=0,text=0,other=0,pooled=enabled}
    http.request=transport
end
function M.begin(_,fast)
    stamp=assert(os.getenv("KO_HOME")).."/cache/leaf-"..parent.."-"..os.time().."-"
    enabled=fast
    if installed then return end
    local content=require("weread.lib.content")
    local init=content.ensure_reader_state
    content.ensure_reader_state=function(client,book)
        worker(tostring(book.book_id or book.bookId or ""))
        return init(client,book)
    end
    local downloader=require("weread.lib.downloader")
    local perf=downloader._perf
    local time=require("ui/time")
    downloader._perf=function(self,dl,stage,start,...)
        if metrics and (stage=="images_and_finalize" or stage=="save_epub" or stage=="chapter_source") then
            if stage=="save_epub" then metrics.pack=math.floor(tonumber(time.now()-start)/1000) end
            pcall(persist)
        end
        return perf(self,dl,stage,start,...)
    end
    installed=true
end
function M.stats(job)
    if job.lastCount~=job.current or job.result or not job.latest then
        local f=io.open(path(job.id),"rb")
        if f then
            local s=f:read(2048);f:close()
            local ok,data=pcall(json.decode,s)
            if ok then job.latest=data;job.lastCount=job.current end
        end
    end
    return job.latest
end
function M.finish(jobs)
    for _,j in ipairs(jobs) do os.remove(path(j.id));os.remove(path(j.id)..".part") end
end
-- A test process can exercise the transport with a public page and no login.
function M.selfTest(url)
    assert(url=="https://weread.qq.com/" and not os.getenv("LEAF_DESK_WEB"))
    loadCurl()
    local ltn12=require("ltn12")
    for n=1,3 do
        local output={}
        local started=socket.gettime()
        local _,code,headers,_,reuse=request{method="GET",url=url,sink=ltn12.sink.table(output)}
        assert(code==200 and #table.concat(output)>10000)
        print("public GET",n,code,headers["content-encoding"] or "identity",reuse,math.floor((socket.gettime()-started)*1000))
    end
end
return M
