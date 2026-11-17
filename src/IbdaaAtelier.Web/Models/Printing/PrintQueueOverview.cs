namespace IbdaaAtelier.Web.Models.Printing;

public sealed record PrintQueueCounters(int TerminalId, int Pending, int Printing,
    int NeedsReview, int Failed);

public sealed record PrintQueueOverview(List<PrintQueueCounters> Counters, List<PrintJob> RecentJobs);
