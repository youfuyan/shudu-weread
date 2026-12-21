local root,home=assert(os.getenv("FIX_ROOT")),assert(os.getenv("KO_HOME"))
assert(home:sub(1,#root+6)==root.."/test-" and os.getenv("HOME")==home)
assert(os.getenv("SDL_VIDEO_DRIVER")=="dummy")
require("setupkoenv")
local plug=root.."/weread.koplugin"
package.path=plug.."/?.lua;"..package.path
G_defaults=require("luadefaults"):open()
assert(require("datastorage"):getFullDataDir()==home)
G_reader_settings=require("luasettings"):open(home.."/settings.reader.lua")
G_reader_settings:saveSetting("language","zh_CN")
local device=require("device")
require("document/canvascontext"):init(device)
require("ui/bidi").setup("zh_CN")
local ui=require("ui/uimanager")
local settings=require("weread.lib.settings"):new()
local client=require("weread.lib.client"):new(settings)
function client:request() error("No network in tests") end
local host=setmetatable({ui={},settings=settings,client=client},{__index=dofile(plug.."/main.lua")})
local QR=require("weread.lib.qr_login")
local sync=require("weread.lib.progress_sync")
local function pass(label) print("PASS",label) end
for _,file in ipairs({"ui/menu","ui/common","lib/qr_login","lib/progress_sync"}) do
    assert(loadfile(plug.."/weread/"..file..".lua"))
end
settings:update_auth({cookies={wr_ql="0"},api_key="synthetic",account={name="fixture",login_method="qr",login_time=1}})
local qr=QR:new(host,client,settings)
host.qr_login=qr
local menu=host:getMainMenuItems()
assert(menu[1].text_func()=="微信扫码登录")
local start=qr.start
local starts=0
qr.start=function()starts=starts+1 end
menu[1].callback({})
assert(starts==1)
host.showTransientInfo=function()error("unexpected toast")end
host:renewCookieWithUI()
assert(starts==2)
pass("expired cookie offers QR, no overlapping toast")
local syncState,notice,tries={},nil,0
local prog=setmetatable({
 settings=settings,notify=function(code)notice=code end,
 is_online=function()return true end,
 run_online=function(_,fn)fn();return true end,
 upload_position=function()tries=tries+1;return true,{} end,
 _persist=function(_,_,data)for k,v in pairs(data)do syncState[k]=v end end,
 now=os.time
},sync)
local pos={book_id="fixture",percent=37}
assert(not prog:_upload_snapshot(pos,"manual",true))
assert(tries==0 and notice=="authentication_required" and syncState.pending_upload_position==pos)
pass("unauthenticated upload retains position and does not send")
qr.start=start
local vsync,originalWait,originalEink=0,ui.waitForVSync,device.hasEinkScreen
device.hasEinkScreen=function()return true end
ui.waitForVSync=function()vsync=vsync+1 end
local full=0
local oldDirty=ui.setDirty
ui.setDirty=function(self,w,mode,...)
  if mode=="full" then full=full+1 end
  return oldDirty(self,w,mode,...)
end
host.showTransientInfo=function()end
local screen=device.screen
local width,height=screen:getWidth(),screen:getHeight()
local old=qr.generation
qr:_show_qr("test-login-only-0000000000000000",old)
assert(vsync==2 and full>0 and qr.qr_dialog and qr.qr_dialog.covers_fullscreen)
local d=qr.qr_dialog
local ok,grid=require("ffi/qrencode").qrcode(d.text)
assert(ok)
local bb=screen.bb
local function black(x,y)return bb:getPixel(x,y):getColor8().a<128 end
local x0,y0
for y=0,height-1 do
    for x=0,width-1 do if black(x,y) then x0,y0=x,y;break end end
    if x0 then break end
end
assert(x0 and y0 and x0>0 and y0>0)
local unit=math.floor((width-x0*2)/#grid)
local verified=0
for x=1,#grid do for y=1,#grid do
    local color=black(x0+math.floor((x-0.5)*unit),y0+math.floor((y-0.5)*unit))
    assert(color==(grid[x][y]>=0),"QR pixel mismatch "..x..","..y)
    verified=verified+1
end end
assert(x0>=4*unit and y0>=4*unit)
pass("full refresh and "..verified.." QR modules verified at "..width.."x"..height)
d:onTapClose()
assert(qr.generation>old and not qr.qr_dialog and full>=2)
pass("cancel clears modal and invalidates poll generation")
ui.setDirty=oldDirty
device.hasEinkScreen=originalEink
ui.waitForVSync=originalWait
local answer={succeed=true,webLoginVid="synthetic",accessToken="synthetic-test"}
qr._authenticated_get=function()return {apikey="fixture"},{wr_ql="0"} end
assert(not pcall(qr._complete_protocol,qr,answer,qr.generation))
assert(settings:get("api_key")=="synthetic" and settings:get("account").name=="fixture")
pass("partial login does not overwrite account")
qr._authenticated_get=function(_,_,jar)return {name="mock",apikey="fixture"},jar end
qr:_complete_protocol(answer,qr.generation)
local persisted=require("weread.lib.settings"):new()
assert(persisted:is_cookie_configured() and persisted:is_api_configured())
assert(menu[1].text_func():find("mock"))
pass("valid simulated login saved and reloaded")
assert(prog:_upload_snapshot(pos,"manual",true))
assert(tries==1 and notice=="upload_success" and syncState.pending_upload_position==false)
pass("progress can be sent after re-login")
settings:merge_set_cookie("wr_skey=; Path=/; Max-Age=0, wr_vid=; Path=/")
assert(not settings:is_cookie_configured() and settings:is_api_configured() and menu[1].text_func()=="微信扫码登录")
pass("server logout respected, stale name no longer blocks QR")
