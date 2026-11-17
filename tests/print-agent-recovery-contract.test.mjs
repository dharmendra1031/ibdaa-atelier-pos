import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");
const controller = read("src/IbdaaAtelier.Web/Controllers/InvoicesController.cs");
const api = read("src/IbdaaAtelier.Web/Controllers/PrintAgentController.cs");
const queue = read("src/IbdaaAtelier.Web/Services/PrintQueueService.cs");
const agent = read("src/IbdaaAtelier.PrintAgent/Program.cs");
const pos = read("src/IbdaaAtelier.Web/wwwroot/js/pos.js");
const view = read("src/IbdaaAtelier.Web/Views/Pos/Index.cshtml");

test("reprint is explicit, and a stuck job requires paper confirmation", () => {
    assert.match(controller, /bool reprint = false/);
    assert.match(controller, /bool confirmMissing = false/);
    assert.match(queue, /job.Status == "Completed" && reprint/);
    assert.match(queue, /job.Status == "Processing" && reprint && confirmMissing/);
    assert.match(queue, /job.StartedAtUtc < DateTime.UtcNow.AddMinutes\(-2\)/);
    assert.match(queue, /job.Status == "Processing" && reprint\)/);
    assert.match(view, /id="printBoundInvoice"/);
    assert.match(pos, /window.confirm\(text\(/);
    assert.match(pos, /printInvoice\(orderId, tab, true, true\)/);
    assert.match(pos, /printNeedsReview = true/);
});

test("attempt numbers prevent a stale agent from completing a new print", () => {
    assert.match(api, /Attempt = job.Attempts/);
    assert.match(api, /GetClaimedAsync\(terminalId.Value, jobId, attempt, ct\)/);
    assert.match(api, /CompleteAsync\(terminalId.Value, jobId, attempt,/);
    assert.match(queue, /job.Attempts != attempt/);
    assert.match(queue, /UPDLOCK, HOLDLOCK/);
    assert.match(queue, /j.Attempts == attempt/);
    assert.match(agent, /job.Attempt/);
    assert.match(agent, /\?attempt=\{attempt\}/);
});

test("returning payments reprint only when a new payment was recorded", () => {
    assert.match(pos, /!!boundInvoiceId && !result.replayed, result.replayed/);
    assert.match(pos, /replayed \? \{ printed: true \} : await printInvoice/);
    assert.match(pos, /printInvoice\(orderId, tab, reprint\)/);
    assert.match(pos, /for \(let attempt = 0; attempt < 45; attempt\+\+\)/);
});

test("invoice preview is labelled approximate until saved", () => {
    assert.match(view, /id="invoiceNumberLabel"/);
    assert.match(view, /Next \(est\.\)/);
    assert.match(pos, /invoiceNumberView.textContent = String\(invoice.orderId\)/);
});
