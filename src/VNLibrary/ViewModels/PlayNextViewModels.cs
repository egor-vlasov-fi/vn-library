using System.Windows.Media;
using VNLibrary.Core.Models;
using VNLibrary.Services;

namespace VNLibrary.ViewModels;

/// <summary>
/// v1.18 one Play Next row (Continue, Desktop and TV). Keyed by the library entry's id; the entry may have been deleted, in which
/// case the row keeps the title it was queued with and only offers Remove.
/// </summary>
public sealed class PlayNextRowViewModel : ObservableObject
{
    public PlayNextRowViewModel(Guid id) => Id = id;

    public Guid Id { get; }

    private EntryViewModel? _entry;
    public EntryViewModel? Entry
    {
        get => _entry;
        private set
        {
            if (ReferenceEquals(_entry, value)) return;
            if (_entry is not null) _entry.PropertyChanged -= EntryChanged;
            _entry = value;
            if (_entry is not null) _entry.PropertyChanged += EntryChanged;
            Raise(); Raise(nameof(Cover)); Raise(nameof(IsCurrent));
        }
    }

    private void EntryChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EntryViewModel.Cover)) Raise(nameof(Cover));
        else if (e.PropertyName == nameof(EntryViewModel.IsCurrent)) Raise(nameof(IsCurrent));
        else if (e.PropertyName == nameof(EntryViewModel.IsRunning)) Raise(nameof(IsRunning));
    }

    private ImageSource? _placeholder;
    public ImageSource? Cover => _entry?.Cover ?? (_placeholder ??= Art.CoverPlaceholder(Title, Edition ?? ""));
    public bool IsCurrent => _entry?.IsCurrent == true;
    public bool IsRunning => _entry?.IsRunning == true;

    private int _position;
    public int Position { get => _position; private set { if (Set(ref _position, value)) Raise(nameof(PositionText)); } }
    public string PositionText => Position.ToString();

    private string _title = "";
    public string Title { get => _title; private set => Set(ref _title, value); }
    private string? _edition;
    public string? Edition { get => _edition; private set { if (Set(ref _edition, value)) { Raise(nameof(Subtitle)); Raise(nameof(HasSubtitle)); } } }
    /// <summary>Edition and source ("Full Voice · Local", "Steam"), so two editions of one title are told apart.</summary>
    public string Subtitle => _entry is { } e ? e.EditionSourceText : Edition ?? "";
    public bool HasSubtitle => Subtitle.Length > 0;

    private PlayNextState _state;
    public PlayNextState State
    {
        get => _state;
        private set
        {
            if (!Set(ref _state, value)) return;
            Raise(nameof(CanPlay)); Raise(nameof(IsRemoved)); Raise(nameof(IsUnavailable)); Raise(nameof(CanOpenGame));
        }
    }
    public bool CanPlay => _state == PlayNextState.Ready;
    public bool IsRemoved => _state == PlayNextState.Removed;
    public bool IsUnavailable => _state == PlayNextState.Unavailable;
    /// <summary>The game still exists in the library (its menu and details can open).</summary>
    public bool CanOpenGame => _entry is not null;

    private string _stateLabel = "";
    public string StateLabel { get => _stateLabel; private set => Set(ref _stateLabel, value); }
    private bool _isUpNext;
    public bool IsUpNext { get => _isUpNext; private set => Set(ref _isUpNext, value); }

    private bool _canMoveUp, _canMoveDown;
    public bool CanMoveUp { get => _canMoveUp; private set => Set(ref _canMoveUp, value); }
    public bool CanMoveDown { get => _canMoveDown; private set => Set(ref _canMoveDown, value); }

    public string PlayName => $"Play {Title}";
    public string UpName => $"Move {Title} earlier";
    public string DownName => $"Move {Title} later";
    /// <summary>v1.27 the only game in the queue (TV: one large poster).</summary>
    private bool _isOnly;
    public bool IsOnly { get => _isOnly; private set => Set(ref _isOnly, value); }
    /// <summary>v1.27 TV poster: its place in the queue, the title and its state.</summary>
    public string PosterName => $"Play Next {Position}: {Title}. {StateLabel}";
    public string RemoveName => $"Remove {Title} from Play Next";

    public void Update(PlayNextRow row, EntryViewModel? entry, int count)
    {
        Entry = entry;
        Title = entry?.Title ?? (row.Item.Title.Length > 0 ? row.Item.Title : "Unknown game");
        Edition = row.Item.Edition;
        Raise(nameof(Subtitle)); Raise(nameof(HasSubtitle));
        Position = row.Position;
        State = row.State;
        StateLabel = row.Label;
        IsUpNext = row.IsUpNext;
        CanMoveUp = row.Position > 1;
        CanMoveDown = row.Position < count;
        IsOnly = count == 1;
        Raise(nameof(PosterName));
        Raise(nameof(PlayName)); Raise(nameof(UpName)); Raise(nameof(DownName)); Raise(nameof(RemoveName));
    }

    public override string ToString() => Title;
}

/// <summary>v1.18 one "Pick from my library" result: the game, why it matched, and whether it is already in Play Next.</summary>
public sealed class PickRowViewModel : ObservableObject
{
    public PickRowViewModel(EntryViewModel entry, string reason, bool canPlay, string availability)
    {
        Entry = entry; Reason = reason; CanPlay = canPlay; Availability = availability;
    }

    public EntryViewModel Entry { get; }
    public Guid Id => Entry.Id;
    public string Title => Entry.Title;
    public string Subtitle => Entry.EditionSourceText;
    public bool HasSubtitle => Subtitle.Length > 0;
    public ImageSource? Cover => Entry.Cover;
    public string Reason { get; }
    public bool CanPlay { get; }
    public string Availability { get; }
    public string PlayName => $"Play {Title}";
    public string ShowName => $"Show {Title}";

    private bool _queued;
    public bool IsQueued
    {
        get => _queued;
        set { if (Set(ref _queued, value)) { Raise(nameof(QueueText)); Raise(nameof(QueueName)); Raise(nameof(QueueIcon)); } }
    }
    public string QueueText => _queued ? "In Play Next" : "Add to Play Next";
    public string QueueName => _queued ? $"Remove {Title} from Play Next" : $"Add {Title} to Play Next";
    public string QueueIcon => _queued ? "" : "";

    public override string ToString() => Title;
}
