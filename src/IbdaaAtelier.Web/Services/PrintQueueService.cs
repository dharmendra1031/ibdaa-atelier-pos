using System.Data;
using System.Security.Cryptography;
using IbdaaAtelier.Web.Data;
using IbdaaAtelier.Web.Models.Printing;
using Microsoft.EntityFrameworkCore;

namespace IbdaaAtelier.Web.Services;

public sealed class PrintQueueService(AtelierDbContext db)
{
    public async Task<bool> AuthenticateAsync(int terminalId, string? token, CancellationToken ct)
    {
        if (terminalId <= 0 || token?.Length != 64 || !token.All(Uri.IsHexDigit))
            return false;

        var hash = await db.PrintTerminals.AsNoTracking()
            .Where(t => t.TerminalId == terminalId && t.IsActive)
            .Select(t => t.TokenHash).SingleOrDefaultAsync(ct);
        if (hash is null) return false;

        var actual = SHA256.HashData(Convert.FromHexString(token));
        return CryptographicOperations.FixedTimeEquals(actual, Convert.FromHexString(hash));
    }

    public async Task<PrintJob> QueueAsync(long orderId, int terminalId, CancellationToken ct,
        bool reprint = false, bool confirmMissing = false)
    {
        if (orderId <= 0 || terminalId <= 0)
            throw new ArgumentException("Valid invoice and cashier printer are required.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Orders.AnyAsync(o => o.OrderId == orderId, ct))
            throw new ArgumentException("Invoice not found.");
        if (!await db.PrintTerminals.AnyAsync(t => t.TerminalId == terminalId && t.IsActive, ct))
            throw new InvalidOperationException("This cashier printer is not configured or is disabled.");

        var job = await db.PrintJobs.FromSqlInterpolated(
            $"SELECT * FROM dbo.PrintJobs WITH (UPDLOCK, HOLDLOCK) WHERE OrderId = {orderId} AND TerminalId = {terminalId}")
            .SingleOrDefaultAsync(ct);

        if (job is null)
        {
            job = new PrintJob { OrderId = orderId, TerminalId = terminalId };
            db.PrintJobs.Add(job);
        }
        else if (job.Status == "Failed" ||
                 (job.Status == "Completed" && reprint) ||
                 (job.Status == "Processing" && reprint && confirmMissing &&
                  job.StartedAtUtc < DateTime.UtcNow.AddMinutes(-2)))
        {
            // Reprints require a new action; uncertain prints also need cashier confirmation.
            job.Status = "Pending";
            job.ErrorMessage = null;
            job.StartedAtUtc = null;
            job.FinishedAtUtc = null;
        }
        else if (job.Status == "Processing" && reprint)
        {
            throw new InvalidOperationException(DisplayStatus(job) == "NeedsReview"
                ? "Check paper and the print queue. Confirm no receipt was printed before retrying."
                : "This invoice is already printing.");
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return job;
    }

    public async Task<PrintQueueOverview> GetOverviewAsync(CancellationToken ct)
    {
        var staleBefore = DateTime.UtcNow.AddMinutes(-2);
        var counts = await db.PrintJobs.AsNoTracking()
            .Where(j => j.Status != "Completed")
            .GroupBy(j => j.TerminalId)
            .Select(g => new
            {
                TerminalId = g.Key,
                Pending = g.Count(j => j.Status == "Pending"),
                Printing = g.Count(j => j.Status == "Processing" &&
                    (j.StartedAtUtc == null || j.StartedAtUtc >= staleBefore)),
                NeedsReview = g.Count(j => j.Status == "Processing" &&
                    j.StartedAtUtc < staleBefore),
                Failed = g.Count(j => j.Status == "Failed")
            }).ToListAsync(ct);
        var recent = await db.PrintJobs.AsNoTracking()
            .OrderByDescending(j => j.PrintJobId).Take(15).ToListAsync(ct);

        return new PrintQueueOverview(
            counts.Select(c => new PrintQueueCounters(c.TerminalId, c.Pending,
                c.Printing, c.NeedsReview, c.Failed)).ToList(), recent);
    }

    public async Task<PrintJob?> GetStatusAsync(long jobId, CancellationToken ct) =>
        await db.PrintJobs.AsNoTracking().SingleOrDefaultAsync(j => j.PrintJobId == jobId, ct);

    public static string DisplayStatus(PrintJob job) =>
        job.Status == "Processing" && job.StartedAtUtc < DateTime.UtcNow.AddMinutes(-2)
            ? "NeedsReview" : job.Status;

    public async Task<PrintJob?> ClaimAsync(int terminalId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var job = await db.PrintJobs.FromSqlInterpolated(
            $"SELECT * FROM dbo.PrintJobs WITH (UPDLOCK, HOLDLOCK) WHERE TerminalId = {terminalId} AND Status = {"Pending"}")
            .OrderBy(j => j.PrintJobId).FirstOrDefaultAsync(ct);
        if (job is null)
        {
            await transaction.CommitAsync(ct);
            return null;
        }

        job.Status = "Processing";
        job.Attempts++;
        job.StartedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return job;
    }

    public async Task<PrintJob?> GetClaimedAsync(int terminalId, long jobId, int attempt, CancellationToken ct) =>
        await db.PrintJobs.AsNoTracking().SingleOrDefaultAsync(
            j => j.TerminalId == terminalId && j.PrintJobId == jobId &&
                 j.Attempts == attempt && j.Status == "Processing", ct);

    public async Task<bool> CompleteAsync(int terminalId, long jobId, int attempt,
        bool accepted, string? error, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var job = await db.PrintJobs.FromSqlInterpolated(
                $"SELECT * FROM dbo.PrintJobs WITH (UPDLOCK, HOLDLOCK) WHERE TerminalId = {terminalId} AND PrintJobId = {jobId}")
            .SingleOrDefaultAsync(ct);
        if (job is null || attempt <= 0 || job.Attempts != attempt) return false;
        if (job.Status is "Completed" or "Failed")
        {
            await transaction.CommitAsync(ct);
            return true;
        }
        if (job.Status != "Processing") return false;

        job.Status = accepted ? "Completed" : "Failed";
        job.ErrorMessage = accepted ? null : (string.IsNullOrWhiteSpace(error) ? "Printer command failed." : error.Trim()[..Math.Min(error.Trim().Length, 300)]);
        job.FinishedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
