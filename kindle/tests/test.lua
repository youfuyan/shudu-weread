-- Standalone LuaJIT integration suite. Never run this in a user's reader.
local root = assert(os.getenv("MULTI_ROOT"))
local home = assert(os.getenv("KO_HOME"))
assert(home:sub(1, #root+6) == root .. "/test-" and os.getenv("HOME") == home)
assert(os.getenv("SDL_VIDEO_DRIVER") == "dummy")
io.stdout:setvbuf("line")
require("setupkoenv")
local plugin_path = root .. "/" .. (os.getenv("MULTI_TREE") or "edit") .. "/weread.koplugin"
package.path = plugin_path .. "/?.lua;" .. package.path
G_defaults = require("luadefaults"):open()
local data = require("datastorage")
assert(data:getFullDataDir() == home)
G_reader_settings = require("luasettings"):open(home .. "/settings.reader.lua")
G_reader_settings:saveSetting("language",arg[1] or "zh_CN")
local Device = require("device")
require("document/canvascontext"):init(Device)
require("ui/bidi").setup(arg[1] or "zh_CN")
local UI = require("ui/uimanager")
local Settings = require("weread.lib.settings")
local Client = require("weread.lib.client")
local Content = require("weread.lib.content")
local Downloader = require("weread.lib.downloader")
local Batch = require("weread.lib.batch")
local lfs = require("libs/libkoreader-lfs")
local socket = require("socket")
local function parse(dir)
    local count=0
    for leaf in lfs.dir(dir) do
        local path=dir.."/"..leaf
        if leaf~="." and leaf~=".." then
            if lfs.attributes(path,"mode")=="directory" then count=count+parse(path)
            elseif leaf:match("%.lua$") then assert(loadfile(path)); count=count+1 end
        end
    end
    return count
end
print("PASS LuaJIT syntax",parse(plugin_path))
print("OK loaded test runtime", Device.screen:getWidth(), Device.screen:getHeight())
local settings = Settings:new()
assert(settings.cache_dir:sub(1,#home) == home)
local p = setmetatable({settings=settings,client=Client:new(settings)}, {__index=dofile(plugin_path .. "/main.lua")})
print("OK loaded plugin",p.version)
if arg[2] ~= "boot" then dofile(root .. "/tests/suite.lua")(p) end
