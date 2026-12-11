namespace LetsControl.Services.Session;

public sealed class Helper(int number, Peer peer)
{
    // Numbered In The Order They Joined, Never Named
    public int Number { get; } = number;

    public bool ControlAllowed { get; internal set; }

    // Their Picture's Link Dropped And Has Not Come Back Yet
    public bool Reconnecting { get; internal set; }

    // Their Relay Link, A New One After Each Resume
    internal Peer Peer { get; set; } = peer;

    internal TaskCompletionSource<string> Ended { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal TaskCompletionSource Connected { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Their Relay Link Closed First, So Their App Is Gone
    internal bool PartnerLeft { get; set; }

    internal bool Resuming { get; set; }

    // When They Last Asked For Control, On The Stopwatch's Clock
    internal long AskedAt { get; set; }
}
