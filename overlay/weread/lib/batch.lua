-- Shudu desktop batch changes, 2026-12-20. AGPL-3.0-only. See overlay/NOTICE and THIRD_PARTY.md.
-- The parent is the sole writer of the WeRead index, library DB and collection.
-- The regular downloader's busy slot covers the entire batch, including gaps
-- between jobs, so existing single-book downloads and prefetch are never evicted.
local BookStore = require("weread.lib.book_store")
local Content = require("weread.lib.content")
local PluginUtil = require("weread.lib.plugin_util")
local UIManager = require("ui/uimanager")
local WeRead = require("weread.lib.protocol")
local worker = require("weread.lib.batch_worker")
local ffi = require("ffi")
local util = require("ffi/util")
local lfs = require("libs/libkoreader-lfs")
local _ = PluginUtil.tr
local Batch = { limit = 2 }
Batch.__index = Batch

local function present(path)
    return lfs.attributes(path, "mode") ~= nil
end

local function hasFull(plugin, book)
    return PluginUtil.file_exists(plugin:getFullBookCachePath(book))
end

local function currentBook(plugin, id)
    local settings = plugin.settings
    local index = settings.store:readSetting("books", {})[id]
    return BookStore.load(settings, id, index)
end

local function addToCollection(path)
    local collection = require("readcollection")
    if not collection.coll then collection:_read() end
    if not collection.coll.weread then collection:addCollection("weread") end
    if not collection:isFileInCollection(path, "weread") then
        collection:addItem(path, "weread")
        collection:write({ weread = true })
    end
end

-- Only remove known files in the directory created by this exact job.
local function cleanup(job)
    if not job.stage then return end
    for name in lfs.dir(job.stage) do
        if name == "stop" or name == "catalog.json" or name == "catalog.json.tmp"
            or name == "metadata.json" or name == "metadata.json.tmp"
            or name:match("%.epub$") or name:match("^thoughts%.db") then
            os.remove(job.stage .. "/" .. name)
        end
    end
    lfs.rmdir(job.stage)
end

function Batch:_launch(job)
    local p, id = self.plugin, job.id
    local s = p.settings
    local record = currentBook(p, id)
    if hasFull(p, record) then return "skipped" end
    local dir = Content.book_resolved_dir(s, id, record)
    local key = dir:lower()
    if self.dirs[key] then return "skipped" end
    self.dirs[key] = true
    job.dir = dir
    if not present(dir) then assert(lfs.mkdir(dir)) end
    -- Respect an existing catalog (and its chapter mappings) when available.
    if present(dir .. "/catalog.json") then
        job.chapters = Content.load_catalog_cache(p.client, s, record)
        if not job.chapters or #job.chapters == 0 then return "catalog" end
    end
    for name in lfs.dir(dir) do
        if name:lower():match(" %- full%.epub$") then return "skipped" end
    end
    local stage = dir .. "/.wr-batch-" .. os.time() .. "-" .. self.next_index
    assert(lfs.mkdir(stage))
    job.stage = stage
    job.buffer = ""
    local pid, fd = util.runInSubProcess(function(_, out)
        worker(job, p.client, s, self.annotations, out)
    end, true)
    if not pid then return "worker" end
    job.pid, job.fd = pid, fd
    self.running[#self.running + 1] = job
end

-- These are numeric counters and fixed result codes, never book or account data.
local function drain(job, done)
    if done then
        -- Only use the blocking EOF reader after waitpid has reaped the child.
        job.buffer = job.buffer .. util.readAllFromFD(job.fd)
    else
        local available = util.getNonBlockingReadSize(job.fd)
        if not available or available <= 0 then return end
        local size = math.min(available, 8192)
        local buf = ffi.new("char[?]", size)
        local n = tonumber(ffi.C.read(job.fd, buf, size))
        if n <= 0 then return end
        job.buffer = job.buffer .. ffi.string(buf, n)
    end
    while true do
        local line, rest = job.buffer:match("^([^\n]*)\n(.*)$")
        if not line then break end
        job.buffer = rest
        local current, total = line:match("^(%d+)/(%d+)$")
        if current then
            job.current, job.total = tonumber(current), tonumber(total)
        else
            job.result = line
        end
    end
end

function Batch:_publish(job)
    local p, s = self.plugin, self.plugin.settings
    local record = currentBook(p, job.id)
    if hasFull(p, record) then return "skipped" end
    assert(Content.book_resolved_dir(s, job.id, record) == job.dir)
    local name
    for file in lfs.dir(job.stage) do
        if file:match("%.epub$") then name = file end
    end
    assert(name and job.total and job.total > 0 and job.current == job.total)
    local path = job.dir .. "/" .. name
    if present(path) then return "skipped" end
    local chapters = Content.load_catalog_cache(p.client, s, { book_id = job.id, cache_dir = job.stage })
    assert(chapters and #chapters == job.total)
    assert(BookStore.stage_full(job.id, job.dir, job.book, path, job.stage))
    local moves = {}
    local catalog = job.dir .. "/catalog.json"
    if not present(catalog) then
        moves[#moves+1] = "catalog.json"
    elseif not job.chapters then
        return "catalog"
    end
    local warning = job.result == "warning"
    if present(job.stage .. "/thoughts.db") then
        local db = job.dir .. "/thoughts.db"
        if present(db) or present(db .. "-wal") or present(db .. "-shm")
            or present(job.stage .. "/thoughts.db-wal") then
            warning = true -- keep any existing thought database intact
        else
            moves[#moves+1] = "thoughts.db"
        end
    end
    moves[#moves+1] = name
    -- The metadata rename is the commit point. Only files created by this
    -- batch may be rolled back if a preceding move or that rename fails.
    moves[#moves+1] = "metadata.json"
    for i, leaf in ipairs(moves) do
        local target = job.dir .. "/" .. leaf
        if (leaf ~= "metadata.json" and present(target))
            or not os.rename(job.stage .. "/" .. leaf, target) then
            for j = i-1, 1, -1 do
                os.rename(job.dir .. "/" .. moves[j], job.stage .. "/" .. moves[j])
            end
            return "storage"
        end
    end
    local indexes = s.store:readSetting("books", {})
    indexes[job.id] = indexes[job.id] or {}
    indexes[job.id].cache_dir = job.dir
    s.store:saveSetting("books", indexes)
    s:flush()
    if p.library_db then
        pcall(function() p.library_db:putChapters(job.id, chapters) end)
    end
    pcall(addToCollection, path)
    return warning and "warning" or "ok"
end

function Batch:_record(job, result)
    pcall(cleanup, job)
    job.chapters = nil
    job.result = result
    self.done = self.done + 1
    if result == "ok" or result == "warning" then
        self.selected[#self.selected + 1] = job.id
        if result == "warning" then self.warnings = self.warnings + 1 end
    elseif result == "skipped" then
        self.skipped = self.skipped + 1
    elseif result == "stopped" then
        self.stopped = self.stopped + 1
    else
        self.failed[#self.failed + 1] = job
    end
end

-- Cooperative cancellation is scoped to the jobs this batch created.
function Batch:stop()
    if self.finished or self.stopping then return end
    self.stopping = true
    for _, job in ipairs(self.running) do
        local file = io.open(job.stage .. "/stop", "w")
        if file then file:close() end
    end
    self.stopped = self.stopped + (self.total - self.next_index + 1)
    self.next_index = self.total + 1
end

function Batch:_finish()
    if self.finished then return end
    self.finished = true
    local d = self.plugin.downloader
    if d._active_job == self then d._active_job = nil end
    if self.standby_guard then pcall(d._releaseStandby, d, self) end
    pcall(d.refresh_shelf)
    self.on_done(self)
end

function Batch:_tick()
    local p = self.plugin
    if not self.stopping and p.library_db and self.account ~= p.library_db:accountKey() then
        self:stop()
    end
    for i = #self.running, 1, -1 do
        local job = self.running[i]
        local done = util.isSubProcessDone(job.pid)
        drain(job, done)
        if done then
            table.remove(self.running, i)
            local result = self.stopping and "stopped" or job.result or "worker"
            if result == "ok" or result == "warning" then
                local ok, value = pcall(self._publish, self, job)
                result = ok and value or "storage"
            end
            self:_record(job, result)
        end
    end
    -- Don't block the UI on a long run of skipped books.
    local attempts = 0
    while not self.stopping and self.next_index <= self.total
        and #self.running < self.limit and attempts < 4 do
        local job = self.jobs[self.next_index]
        self.next_index = self.next_index + 1
        attempts = attempts + 1
        local ok, result = pcall(self._launch, self, job)
        if not ok or result then self:_record(job, ok and result or "storage") end
    end
    if #self.running == 0 and self.next_index > self.total then return self:_finish() end
    if not self.ui_failed then self.on_progress(self) end
end

function Batch:_poll()
    if self.finished then return end
    local ok, err = pcall(self._tick, self)
    if not ok and not self.finished then
        require("weread.lib.logger").err("batch scheduler:", PluginUtil.log_error(err))
        self.ui_failed = true
        self:stop()
        if #self.running == 0 then return self:_finish() end
    end
    if not self.finished then UIManager:scheduleIn(0.35, function() self:_poll() end) end
end

function Batch.start(plugin, books, annotations, on_progress, on_done)
    local d = plugin.downloader
    if d._active_job or d._pending_start or d._scheduled_start then
        plugin:showTransientInfo(_("Another download is already in progress."), 2)
        return false
    end
    local jobs, seen = {}, {}
    for _, book in ipairs(books) do
        local id = tostring(book.book_id or book.bookId or "")
        if id:match("^[%w_%-]+$") and not WeRead.is_mp_book(id) and not seen[id] then
            seen[id] = true
            jobs[#jobs + 1] = { id = id, book = {
                book_id = id, title = book.title or id, author = book.author,
                cover = book.cover, format = book.format, type = book.type,
            } }
        end
    end
    if #jobs == 0 or not plugin:requireLogin(true, false) then return false end
    if not plugin:isNetworkOnline() then plugin:showOffline(_("Batch download")); return false end
    local self = setmetatable({
        jobs = jobs, next_index = 1, running = {}, dirs = {}, selected = {}, failed = {},
        book = jobs[1].book, total = #jobs, done = 0, skipped = 0, stopped = 0, warnings = 0,
        account = plugin.library_db and plugin.library_db:accountKey(),
        plugin = plugin, annotations = annotations, on_progress = on_progress, on_done = on_done,
    }, Batch)
    d._active_job = self
    self.standby_guard = true
    local ok, err = pcall(function()
        d:_beginStandby()
        self.on_progress(self)
        UIManager:scheduleIn(0.1, function() self:_poll() end)
    end)
    if not ok then
        d._active_job = nil
        d:_releaseStandby(self)
        error(err)
    end
    return self
end

return Batch
