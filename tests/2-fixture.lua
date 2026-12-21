-- Only used in a separate, non-shipping test profile.
local home=assert(os.getenv("KO_HOME"))
assert(io.open(home.."/.synthetic-test","r"))
local ui=require("ui/uimanager")
local plugin=require("pluginloader")
local socket=require("socket")
ui:scheduleIn(0.24,function()
    local p=assert(plugin:getPluginInstance("weread"))
    local books={}
    for n, name in ipairs({"山间来信","海边的灯塔","春日笔记","夜航","林中小路","草木与节气","环湖骑行","街角的图书馆","从大山里出发","沿河漫步","星河日记","石桥下的花"}) do
        books[n]={bookId="web"..n, title=name, author=({"小舟","沈川","林木","南风"})[(n-1)%4+1]}
    end
    p.library_db.getShelf=function() return books end
    p.library_db.cacheShelf=function() end
    p.client.get_shelf=function() return {books=books} end
    p.client.get_book_info=function(_,id)
        local b=books[tonumber(id:sub(4))]
        return {bookId=id,title=b.title,author=b.author,publisher="测试出版社",isbn="9780306406157"}
    end
    p.client.gateway=function(_,name,arg)
        assert(name=="/book/chapterinfo")
        return {bookId=arg.bookId,chapters={{title="起程"},{title="途中"},{title="抵达"}}}
    end
    p.settings.is_api_configured=function()return true end
    p.settings.is_cookie_configured=function()return true end
    p.isNetworkOnline=function()return true end
    p.settings:set("cache",{download_book_images=false})
    local C=require("weread.lib.content")
    C.ensure_reader_state=function()end
    C.fetch_catalog=function()
        local chapters={}
        for i=1,8 do chapters[i]={chapterUid=i,title="第"..i.."章"} end
        return chapters
    end
    C.fetch_single_chapter_source=function(client,settings,book,ch)
        socket.sleep(0.30)
        if book.book_id=="web3" and ch.chapterUid==4 and not require("libs/libkoreader-lfs").attributes(home.."/retry") then
            error("test chapter failure")
        end
        return "<p>风轻轻地吹过了桥。"..book.book_id.." #"..ch.chapterUid.."</p>"
    end
    p.client.get_chapter_underlines=function()return true,{underlines={}} end
end)
