import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");
const queue = read("src/IbdaaAtelier.Web/Services/PrintQueueService.cs");
const controller = read("src/IbdaaAtelier.Web/Controllers/ShopSettingsController.cs");
const model = read("src/IbdaaAtelier.Web/Models/Masters/ShopSettings.cs");
const overview = read("src/IbdaaAtelier.Web/Models/Printing/PrintQueueOverview.cs");
const view = read("src/IbdaaAtelier.Web/Views/ShopSettings/Index.cshtml");
const agent = read("src/IbdaaAtelier.Web/Controllers/PrintAgentController.cs");

test("admin printer dashboard is read-only and uses the persisted queue", () => {
    assert.match(controller, /\[Authorize\(Roles = "Admin"\)\]/);
    assert.match(controller, /await LoadPrinterInfoAsync\(form, ct\)/);
    assert.match(controller, /await printQueue\.GetOverviewAsync\(ct\)/);
    assert.match(queue, /public async Task<PrintQueueOverview> GetOverviewAsync/);
    assert.match(queue, /db\.PrintJobs\.AsNoTracking\(\)/);
    assert.match(queue, /OrderByDescending\(j => j\.PrintJobId\)\.Take\(15\)/);
    assert.match(queue, /j\.Status != "Completed"/);
    assert.doesNotMatch(queue.slice(queue.indexOf("public async Task<PrintQueueOverview>"), queue.indexOf("public async Task<PrintJob?> GetStatusAsync")), /SaveChangesAsync|QueueAsync\(/);
    assert.match(model, /List<PrintQueueCounters> QueueCounters/);
    assert.match(model, /List<PrintJob> RecentPrintJobs/);
    assert.match(overview, /record PrintQueueCounters\(int TerminalId/);
    assert.doesNotMatch(overview, /Guid|UUID|TokenHash/);
});

test("the queue distinguishes pending, printing, stale and failed jobs", () => {
    assert.match(queue, /Pending = g\.Count\(j => j\.Status == "Pending"\)/);
    assert.match(queue, /Printing = g\.Count\(j => j\.Status == "Processing"/);
    assert.match(queue, /NeedsReview = g\.Count\(j => j\.Status == "Processing"/);
    assert.match(queue, /Failed = g\.Count\(j => j\.Status == "Failed"\)/);
    assert.match(queue, /DateTime\.UtcNow\.AddMinutes\(-2\)/);
    assert.match(queue, /public static string DisplayStatus\(PrintJob job\)/);
    assert.match(view, /PrintQueueService\.DisplayStatus\(job\)/);
    assert.match(view, /queueCounts\?\.NeedsReview/);
    assert.match(view, /queueCounts\?\.Failed/);
});

test("printer overview does not pretend to verify agent connectivity", () => {
    assert.match(view, /not a live agent connection check/);
    assert.match(view, /Refresh for the latest state/);
    assert.match(view, /asp-action="Index" asp-fragment="shopPrinters"/);
    assert.match(view, /Check the paper before retrying from cashier POS/);
    assert.match(view, /No print jobs yet/);
    assert.match(view, /Needs review/);
    assert.match(view, /تحتاج مراجعة/);
    assert.match(view, /<a asp-controller="Orders" asp-action="Details"/);
    assert.doesNotMatch(view, /Agent online|Agent offline|Test print/);
    assert.match(agent, /AuthorizedTerminalAsync/);
    assert.doesNotMatch(view, /TokenHash|X-Print-Token/);
});

test("printer list still retains cashier assignment and one-time secret setup", () => {
    assert.match(view, /NewTerminalToken/);
    assert.match(view, /asp-action="AddPrintTerminal"/);
    assert.match(view, /asp-action="AssignPrintTerminal"/);
    assert.match(view, /asp-action="DisablePrintTerminal"/);
    assert.match(controller, /CashierUserId = cashierUserId/);
    assert.match(view, /Unassigned/);
});
