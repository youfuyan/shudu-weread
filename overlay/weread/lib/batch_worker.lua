-- Shudu desktop batch changes, 2026-12-20. AGPL-3.0-only. See overlay/NOTICE and THIRD_PARTY.md.
-- One private process per book. No UI event loop, shared settings flush, shelf
-- database or collection write is permitted here. Only short status lines go
-- over the pipe. The parent publishes the files after the worker has exited.
local Content = require("weread.lib.content")
local Downloader = require("weread.lib.downloader")
local ffiUtil = require("ffi/util")
local lfs = require("libs/libkoreader-lfs")
local socket = require("socket")

local function verify(path, count)
    local archive = require("ffi/archiver").Reader:new()
    assert(archive:open(path))
    local found = 0
    for entry in archive:iterate() do
        if entry.path:match("^OEBPS/text/chapter%-%d+%.xhtml$") then
            found = found + 1
        end
    end
    local valid = not archive.err and found == count and archive.entries["OEBPS/content.opf"]
        and archive.entries["mimetype"] and archive.entries["OEBPS/nav.xhtml"]
    archive:close()
    assert(valid)
end

return function(job, client, settings, annotations, fd)
    local function send(message)
        assert(ffiUtil.writeToFD(fd, message .. "\n"))
    end
    local reason = "catalog"
    local function run()
        -- This is a fork-local copy. Responses can update this worker's session
        -- in memory without persisting a stale snapshot over the parent's data.
        settings.flush = function() end
        settings.store.flush = function() end
        local book = job.book
        book.cache_dir = job.stage
        Content.ensure_reader_state(client, book)
        local chapters = job.chapters or Content.fetch_catalog(client, book)
        assert(type(chapters) == "table" and #chapters > 0)
        reason = "storage"
        assert(Content.save_catalog_cache(client, settings, book, chapters))

        local pending, wait, saved
        local engine = Downloader:new{
            settings = settings, client = client,
            on_staged = function(ok, path)
                reason = "storage"
                assert(ok and path)
                saved = path
            end,
            -- Run the stock chapter, image, annotation and footnote steps in
            -- order on this process. Never drive the parent's UI scheduler.
            _scheduleGuarded = function(_, _, callback, delay)
                pending, wait = callback, delay or 0.1
            end,
        }
        local dl = engine:_newJob(book, chapters, "full", { include_annotations = annotations })
        pending = function() engine:_step(dl) end
        local last
        reason = "chapter"
        while pending do
            if lfs.attributes(job.stage .. "/stop") then return "stopped" end
            -- The regular single-book UI can offer a partial EPUB. Batch mode
            -- must never register such a file as a completed book.
            if #dl.failed > 0 then return "chapter" end
            local current = #dl.selected
            if current ~= last then
                send(current .. "/" .. dl.total)
                last = current
            end
            if wait and wait > 0 and not dl.footnote_job then socket.sleep(wait) end
            local step = pending
            pending, wait = nil, nil
            step()
        end
        assert(saved and #dl.selected == #chapters and #dl.failed == 0)
        verify(saved, #chapters)
        return dl.annotation_failed_batches > 0 and "warning" or "ok"
    end
    local ok, status = pcall(run)
    send(ok and status or reason)
end
