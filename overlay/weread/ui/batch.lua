-- Shudu desktop batch changes, 2026-12-20. AGPL-3.0-only. See overlay/NOTICE and THIRD_PARTY.md.
local Batch = require("weread.lib.batch")
local ButtonDialog = require("ui/widget/buttondialog")
local UIManager = require("ui/uimanager")
local PluginUtil = require("weread.lib.plugin_util")
local _ = PluginUtil.tr
local T = PluginUtil.T
local M = {}

local function short(title)
    local s = tostring(title or ""):gsub("[%c]", " ")
    local n = 0
    for i in s:gmatch("()[%z\1-\127\194-\244]") do
        n = n + 1
        if n > 15 then return s:sub(1, i-1) .. "…" end
    end
    return s
end

local function status(batch)
    local lines = {
        T(_("Batch download · %1/%2"), batch.done, batch.total),
        T(_("Waiting %1 · Failed %2"), math.max(0, batch.total - batch.next_index + 1), #batch.failed),
    }
    if batch.stopping then lines[2] = _("Stopping after the current request…") end
    for i, job in ipairs(batch.running) do
        local count = job.total and (job.current .. "/" .. job.total) or _("Catalog…")
        lines[#lines+1] = count .. "   " .. short(job.book.title)
    end
    return table.concat(lines, "\n")
end

local function summary(batch)
    local lines = { T(_("Saved %1 · Skipped %2 · Failed %3"), #batch.selected, batch.skipped, #batch.failed) }
    if batch.stopped > 0 then lines[#lines + 1] = T(_("Stopped %1"), batch.stopped) end
    if batch.warnings > 0 then
        lines[#lines + 1] = T(_("%1 saved with incomplete or existing thoughts."), batch.warnings)
    end
    if batch.ui_failed then lines[#lines + 1] = _("The batch was interrupted.") end
    local reasons = { worker = _("Worker failed"), storage = _("Save failed"),
        catalog = _("Catalog unavailable"), chapter = _("Incomplete chapters") }
    for i, job in ipairs(batch.failed) do
        if i > 4 then lines[#lines+1] = "…"; break end
        lines[#lines+1] = short(job.book.title) .. " · " .. (reasons[job.result] or _("Worker failed"))
    end
    return table.concat(lines, "\n")
end

local function confirmBooks(plugin, books, refresh)
    local dialog, progress, previous, last, previous_jobs
    local function update(batch)
        local now = os.time()
        if progress and last == now and previous_jobs == #batch.running
            and not batch.stopping and not previous:find(_("Catalog…"), 1, true) then return end
        local title = status(batch)
        if previous == title then return end
        previous, last = title, now
        previous_jobs = #batch.running
        if progress then
            progress:setTitle(title)
            return
        end
        progress = ButtonDialog:new{
            title = title, dismissable = false, stop_events_propagation = true,
            buttons = {{{
                id = "batch_stop", text = _("Stop this batch"),
                callback = function()
                    if batch.stopping or batch.finished then return end
                    batch:stop()
                    update(batch)
                end,
            }}},
        }
        UIManager:show(progress)
    end
    local function done(batch)
        if progress then UIManager:close(progress) end
        if refresh then pcall(refresh) end
        local retry, buttons, result = {}, {}
        for _, job in ipairs(batch.failed) do retry[#retry + 1] = job.book end
        if #retry > 0 then
            buttons[#buttons+1] = {{
                id = "batch_retry", text = T(_("Retry failed (%1)"), #retry),
                callback = function()
                    UIManager:close(result)
                    confirmBooks(plugin, retry, refresh)
                end,
            }}
        end
        buttons[#buttons+1] = {{ id = "batch_close", text = _("Close"),
            callback = function() UIManager:close(result) end }}
        result = ButtonDialog:new{ title = summary(batch), buttons = buttons }
        UIManager:show(result)
    end
    local function start(annotations)
        UIManager:close(dialog)
        Batch.start(plugin, books, annotations, update, done)
    end
    dialog = ButtonDialog:new{
        title = T(_("Download %1 full books, up to %2 at once?\nExisting full books will be skipped."), #books, Batch.limit)
            .. "\n" .. _("Downloading underlines and thoughts may significantly increase download time."),
        buttons = {
            {{ id = "batch_text", text = _("Download text only"),
                callback = plugin:safeCallback(_("Batch download"), function() start(false) end) }},
            {{ id = "batch_notes", text = _("Download with underlines and thoughts"),
                callback = plugin:safeCallback(_("Batch download"), function() start(true) end) }},
            {{ id = "batch_cancel", text = _("Cancel"), callback = function() UIManager:close(dialog) end }},
        },
    }
    UIManager:show(dialog)
end

function M.confirm(plugin, picked, refresh)
    local books, seen = {}, {}
    -- Keep the original shelf order, including selections made across searches.
    for _, book in ipairs(plugin.shelf_regular or {}) do
        local id = tostring(book.book_id or book.bookId or "")
        if picked[id] and not seen[id] then
            books[#books+1] = book
            seen[id] = true
        end
    end
    if #books > 0 then confirmBooks(plugin, books, refresh) end
end

return M
