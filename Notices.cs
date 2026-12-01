namespace BluberryJam;

public sealed class NoticeChoice
{
    public string Id { get; set; } = "";
    public string Reply { get; set; } = "";
    public bool ReplyOn { get; set; } = true;
    public bool SoundOn { get; set; } = true;
    public string Chord { get; set; } = "";
}

public static class Notices
{
    public static readonly (string Name, string[] Notes)[] Chords =
    [
        ("Do Mi So", ["Do", "Mi", "So"]),
        ("Re Fa La", ["Re", "Fa", "La"]),
        ("Mi So Ti", ["Mi", "So", "Ti"]),
        ("Fa La High Do", ["Fa", "La", "High Do"]),
        ("So Ti High Do", ["So", "Ti", "High Do"]),
        ("Do Re Mi", ["Do", "Re", "Mi"]),
        ("Fa So La", ["Fa", "So", "La"]),
        ("Do So", ["Do", "So"]),
        ("Mi Ti", ["Mi", "Ti"]),
        ("Re La", ["Re", "La"])
    ];

    public static readonly NoticeKind[] Kinds =
    [
        new("sub", "Sub", "@nick W", "Do Re Mi", "Someone subscribes"),
        new("resub", "Resub", "@nick W", "Do Re Mi", "Someone resubscribes"),
        new("subgift", "Gifted sub", "@nick W", "So Ti High Do", "Someone gifts a subscription"),
        new("anonsubgift", "Anonymous gift", "@nick W", "So Ti High Do", "An anonymous gifted subscription"),
        new("submysterygift", "Community gifts", "@nick W", "So Ti High Do", "A batch of community gift subscriptions"),
        new("giftpaidupgrade", "Gift kept going", "@nick W", "Fa So La", "Someone continues a gifted subscription"),
        new("anongiftpaidupgrade", "Anonymous gift kept going", "@nick W", "Fa So La", "Someone continues an anonymous gift"),
        new("primepaidupgrade", "Prime to paid", "@nick W", "Fa So La", "A Prime subscription becomes paid"),
        new("standardpayforward", "Pay it forward", "@nick W", "Re Fa La", "Someone gifts the next person"),
        new("communitypayforward", "Community pay forward", "@nick W", "Re Fa La", "A community gift is passed on"),
        new("raid", "Raid", "Welcome to the channel Raiders!", "Do Mi So", "Another channel raids in"),
        new("unraid", "Raid cancelled", "", "Do Mi So", "A raid is cancelled"),
        new("announcement", "Announcement", "", "Fa La High Do", "A channel announcement"),
        new("bitsbadgetier", "Bits badge", "@nick W", "Mi So Ti", "Someone earns a Bits badge"),
        new("viewermilestone", "Watch milestone", "", "Mi Ti", "Someone reaches a watch milestone"),
        new("ritual", "New chatter", "", "Do So", "Someone chats for the first time"),
        new("sharedchatnotice", "Shared chat", "", "Re La", "A shared chat notice")
    ];

    public static string ChordName(string? name)
    {
        foreach (var chord in Chords)
        {
            if (chord.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return chord.Name;
        }

        return Chords[0].Name;
    }

    public static string[] ChordNotes(string? name)
    {
        var chosen = ChordName(name);
        foreach (var chord in Chords)
        {
            if (chord.Name == chosen)
                return chord.Notes;
        }

        return Chords[0].Notes;
    }

    public sealed record NoticeKind(string Id, string Label, string Reply, string Chord, string About);
}
