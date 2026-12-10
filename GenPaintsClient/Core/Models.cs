using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GenPaintsClient.Core;

public enum UserStatus { Available, Busy, Away, BeRightBack, Offline }

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    protected void Raise([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

public static class StatusText
{
    public static string Of(UserStatus s) => s switch
    {
        UserStatus.Available => "Available",
        UserStatus.Busy => "Busy",
        UserStatus.Away => "Away",
        UserStatus.BeRightBack => "Be right back",
        _ => "Offline"
    };
}

// someone in the contact list
public sealed class Contact : Observable
{
    private string _nick, _prefix = "", _realName, _awayMessage;
    private bool _isAway, _isVisible = true, _isOnline = true;

    public Contact(string nick, ContactGroup group) { _nick = nick; Group = group; }

    public ContactGroup Group { get; }

    // can be more than one, e.g. someone with both @ and +
    public HashSet<char> PrefixSet { get; } = new();

    public void UpdatePrefix(string prefixChars)
    {
        foreach (var ch in prefixChars)
            if (PrefixSet.Contains(ch)) { Prefix = ch.ToString(); return; }
        Prefix = "";
    }

    public string Nick { get => _nick; set { if (Set(ref _nick, value)) { Raise(nameof(DisplayName)); } } }
    public string Prefix { get => _prefix; set { if (Set(ref _prefix, value ?? "")) { Raise(nameof(DisplayName)); Raise(nameof(RoleText)); } } }
    public string RealName { get => _realName; set { if (Set(ref _realName, value)) Raise(nameof(PersonalMessage)); } }
    public string AwayMessage { get => _awayMessage; set { if (Set(ref _awayMessage, value)) { Raise(nameof(PersonalMessage)); Raise(nameof(Status)); } } }
    public bool IsAway { get => _isAway; set { if (Set(ref _isAway, value)) { Raise(nameof(Status)); Raise(nameof(PersonalMessage)); } } }
    public bool IsOnline { get => _isOnline; set { if (Set(ref _isOnline, value)) Raise(nameof(Status)); } }
    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }

    public string DisplayName => Nick;
    public string RoleText => Prefix switch
    {
        "~" => "Owner", "&" => "Admin", "@" => "Operator", "%" => "Half-op", "+" => "Voice", _ => ""
    };

    public UserStatus Status
    {
        get
        {
            if (!IsOnline) return UserStatus.Offline;
            if (!IsAway) return UserStatus.Available;
            var a = AwayMessage ?? "";
            if (a.Contains("busy", StringComparison.OrdinalIgnoreCase) || a.Contains("dnd", StringComparison.OrdinalIgnoreCase)) return UserStatus.Busy;
            if (a.Contains("brb", StringComparison.OrdinalIgnoreCase) || a.Contains("right back", StringComparison.OrdinalIgnoreCase)) return UserStatus.BeRightBack;
            return UserStatus.Away;
        }
    }

    public string PersonalMessage
    {
        get
        {
            if (IsAway && !string.IsNullOrWhiteSpace(AwayMessage)) return AwayMessage;
            if (!string.IsNullOrWhiteSpace(RealName) && !string.Equals(RealName, Nick, StringComparison.OrdinalIgnoreCase)) return RealName;
            return null;
        }
    }

    internal int Rank(string prefixChars)
    {
        if (string.IsNullOrEmpty(Prefix)) return prefixChars.Length;
        int i = prefixChars.IndexOf(Prefix[0]);
        return i < 0 ? prefixChars.Length : i;
    }
}

public enum GroupKind { Conversations, Channel }

// a group in the contact list. every channel you join is one, plus the Friends group at the top
public sealed class ContactGroup : Observable
{
    private bool _isExpanded = true, _isVisible = true;
    private string _topic;

    public ContactGroup(string name, GroupKind kind) { Name = name; Kind = kind; Contacts.CollectionChanged += (_, _) => RaiseCounts(); }

    public string Name { get; set; }
    public GroupKind Kind { get; }
    public bool IsChannel => Kind == GroupKind.Channel;
    public ObservableCollection<Contact> Contacts { get; } = new();

    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }
    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }
    public string Topic { get => _topic; set => Set(ref _topic, value); }

    public string CountText => $"({Contacts.Count(c => c.Status != UserStatus.Offline)}/{Contacts.Count})";
    public void RaiseCounts() => Raise(nameof(CountText));

    public Contact Find(string nick) => Contacts.FirstOrDefault(c => string.Equals(c.Nick, nick, StringComparison.OrdinalIgnoreCase));

    // ops at the top then alphabetical. binary search because big channels have like 1000+ people
    public void InsertSorted(Contact c, string prefixChars)
    {
        int rank = c.Rank(prefixChars);
        int lo = 0, hi = Contacts.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            var o = Contacts[mid];
            int r = o.Rank(prefixChars);
            int cmp = r != rank ? r.CompareTo(rank) : string.Compare(o.Nick, c.Nick, StringComparison.OrdinalIgnoreCase);
            if (cmp < 0) lo = mid + 1; else hi = mid;
        }
        Contacts.Insert(lo, c);
    }

    public void Resort(Contact c, string prefixChars)
    {
        if (Contacts.Remove(c)) InsertSorted(c, prefixChars);
    }
}

public enum LineKind { Message, Action, Notice, System, Error, Nudge, Topic }

public sealed class ChatLine
{
    public LineKind Kind { get; init; }
    public string Sender { get; init; }
    public string Text { get; init; }
    public DateTime Time { get; init; } = DateTime.Now;
    public bool IsSelf { get; init; }
    public bool IsHighlight { get; init; }
}

// a channel, a private chat, or the server window
public sealed class Conversation : Observable
{
    private string _topic, _target;
    private bool _isJoined = true;
    private readonly Dictionary<string, DateTime> _typing = new(StringComparer.OrdinalIgnoreCase);

    public Conversation(string target, bool isChannel, bool isServer = false)
    {
        _target = target; IsChannel = isChannel; IsServer = isServer;
    }

    public string Target { get => _target; set { if (Set(ref _target, value)) Raise(nameof(Title)); } }
    public bool IsChannel { get; }
    public bool IsServer { get; }
    public string Title => IsServer ? "Server messages" : Target;
    public ContactGroup Members { get; set; }
    public List<ChatLine> Lines { get; } = new();
    public string Topic { get => _topic; set => Set(ref _topic, value); }
    public bool IsJoined { get => _isJoined; set => Set(ref _isJoined, value); }
    public DateTime? LastReceived { get; private set; }

    public event Action<ChatLine> LineAdded;
    public event Action TypingChanged;

    public void Add(ChatLine line)
    {
        Lines.Add(line);
        if (Lines.Count > 2000) Lines.RemoveRange(0, 500);
        if (!line.IsSelf && line.Kind is LineKind.Message or LineKind.Action) LastReceived = line.Time;
        if (line.Sender != null) _typing.Remove(line.Sender);
        LineAdded?.Invoke(line);
        TypingChanged?.Invoke();
    }

    public void SetTyping(string nick, bool typing)
    {
        if (typing) _typing[nick] = DateTime.Now; else _typing.Remove(nick);
        TypingChanged?.Invoke();
    }

    public IReadOnlyList<string> TypingNicks
    {
        get
        {
            foreach (var k in _typing.Where(kv => (DateTime.Now - kv.Value).TotalSeconds > 8).Select(kv => kv.Key).ToList())
                _typing.Remove(k);
            return _typing.Keys.ToList();
        }
    }
}
