using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.ViewModels;

/// <summary>v0.7.3 one report in the list.</summary>
public sealed class FeedbackItem : ObservableObject
{
    private string _status, _note;
    private ImageSource? _picture;
    public FeedbackItem(FeedbackReport r) { Report = r; _status = r.Status; _note = r.AdminNote; }
    public FeedbackReport Report { get; }
    public string Id => Report.Id;
    public bool IsBug => Report.Kind == "bug";
    public string KindText => IsBug ? "Problem" : "Request";
    public string KindGlyph => IsBug ? "\uEBE8" : "\uE82F";
    public string Title => Report.Title;
    public string Details => Report.Details;
    public bool HasDetails => Report.Details.Trim().Length > 0;
    public string Meta => string.Join("  ·  ", new[] { Report.CreatedByName, Report.CreatedAt.LocalDateTime.ToString("dd MMM yyyy, h:mm tt"),
                                                        Report.Section.Length > 0 ? Report.Section : "", Report.AppVersion.Length > 0 ? "v" + Report.AppVersion : "" }.Where(x => x.Length > 0));
    public string Status { get => _status; set { if (Set(ref _status, value ?? "open")) OnPropertyChanged(nameof(StatusText)); } }
    public string StatusText => FeedbackViewModel.StatusName(_status);
    public string Note { get => _note; set { if (Set(ref _note, value ?? "")) OnPropertyChanged(nameof(HasNote)); } }
    public bool HasNote => _note.Trim().Length > 0;
    public ImageSource? Picture { get => _picture; set { if (Set(ref _picture, value)) OnPropertyChanged(nameof(HasPicture)); } }
    public bool HasPicture => _picture != null;
    public bool CanDelete => FeedbackViewModel.IsAdmin || (Report.CreatedBy == AppSession.User?.Id && Report.Status == "open");
}

/// <summary>
/// v0.7.3 the bug icon in the side bar: anyone reports a problem or asks for a feature (with a picture of PromoSys if they like);
/// they see their own reports and what the Admin answered. The Admin sees everyone's, sets the status and writes a note.
/// </summary>
public sealed class FeedbackViewModel : ObservableObject
{
    public static readonly (string Key, string Name)[] Statuses = { ("open", "Open"), ("planned", "Planned"), ("done", "Done"), ("wontfix", "Closed") };
    public static string StatusName(string key) => Statuses.FirstOrDefault(s => s.Key == key).Name ?? "Open";
    public static bool IsAdmin => AppSession.IsAdmin;

    private bool _isBug = true, _attach = true, _busy;
    private string _title = "", _details = "", _message = "";
    private FeedbackItem? _selected;

    public FeedbackViewModel(string section, Func<byte[]?>? screenshot)
    {
        Section = section; _screenshot = screenshot;
        SendCommand = new RelayCommand(async _ => await SendAsync(), _ => !_busy && _title.Trim().Length > 0);
        RefreshCommand = new RelayCommand(async _ => await LoadAsync(), _ => !_busy);
        SaveStatusCommand = new RelayCommand(async p => await SaveStatusAsync(p as FeedbackItem), _ => IsAdmin && !_busy);
        DeleteCommand = new RelayCommand(async p => await DeleteAsync(p as FeedbackItem), p => p is FeedbackItem { CanDelete: true } && !_busy);
    }

    private readonly Func<byte[]?>? _screenshot;
    public string Section { get; }
    public ObservableCollection<FeedbackItem> Items { get; } = new();
    public IReadOnlyList<string> StatusKeys { get; } = Statuses.Select(s => s.Key).ToList();
    public ICommand SendCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand SaveStatusCommand { get; }
    public ICommand DeleteCommand { get; }

    public bool IsBug { get => _isBug; set { if (Set(ref _isBug, value)) { OnPropertyChanged(nameof(IsRequest)); OnPropertyChanged(nameof(TitleHint)); } } }
    public bool IsRequest { get => !_isBug; set => IsBug = !value; }
    public string TitleHint => _isBug ? "What went wrong? (e.g. Print button missing after submit)" : "What would help you? (e.g. Sort payments by bank)";
    public string Title { get => _title; set { if (Set(ref _title, value ?? "")) CommandManager.InvalidateRequerySuggested(); } }
    public string Details { get => _details; set => Set(ref _details, value ?? ""); }
    public bool AttachPicture { get => _attach; set => Set(ref _attach, value); }
    public bool CanAttach => _screenshot != null;
    public string Message { get => _message; set => Set(ref _message, value ?? ""); }
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string ListTitle => IsAdmin ? "Everyone's reports and requests" : "Your reports and requests";
    public bool HasItems => Items.Count > 0;
    public int OpenCount => Items.Count(i => i.Status == "open");
    public FeedbackItem? Selected { get => _selected; set => Set(ref _selected, value); }

    public async Task LoadAsync()
    {
        if (!AppSession.IsOnline) { Message = "Reports need the internet."; return; }
        IsBusy = true;
        try
        {
            var rows = await PromoApi.Instance.FeedbackAsync();
            Items.Clear();
            foreach (var r in rows) Items.Add(new FeedbackItem(r));
            OnPropertyChanged(nameof(HasItems)); OnPropertyChanged(nameof(OpenCount));
            var pics = Items.Where(i => i.Report.Picture.Length > 0).ToList();
            if (pics.Count > 0)
            {
                var imgs = await AssetStore.LoadThumbsAsync(pics.Select(i => i.Report.Picture).Distinct(), 640);
                foreach (var i in pics) if (imgs.TryGetValue(i.Report.Picture, out var img)) i.Picture = img;
            }
        }
        catch (Exception ex) { Message = "Could not load the reports: " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task SendAsync()
    {
        IsBusy = true; Message = "";
        try
        {
            string hash = "";
            if (_attach && _screenshot?.Invoke() is { Length: > 0 } png)
            {
                var img = ImageLoader.Decode(png);
                if (img != null) { hash = AssetStore.Register(img); await AssetStore.UploadAsync(new[] { hash }); }
            }
            var title = _title.Trim(); if (title.Length > 120) title = title[..120];
            var details = _details.Trim(); if (details.Length > 4000) details = details[..4000];
            await PromoApi.Instance.AddFeedbackAsync(_isBug ? "bug" : "request", title, details, Section, hash);
            Title = ""; Details = "";
            Message = "✔  Sent to the Admin - you can follow it below.";
            await LoadAsync();
        }
        catch (Exception ex) { Message = "Could not send: " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task SaveStatusAsync(FeedbackItem? i)
    {
        if (i == null) return;
        IsBusy = true;
        try { await PromoApi.Instance.UpdateFeedbackAsync(i.Id, i.Status, i.Note.Trim()); Message = $"✔  \"{i.Title}\" is {i.StatusText.ToLowerInvariant()}."; OnPropertyChanged(nameof(OpenCount)); }
        catch (Exception ex) { Message = "Could not save: " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task DeleteAsync(FeedbackItem? i)
    {
        if (i == null) return;
        IsBusy = true;
        try { await PromoApi.Instance.DeleteFeedbackAsync(i.Id); Items.Remove(i); OnPropertyChanged(nameof(HasItems)); OnPropertyChanged(nameof(OpenCount)); }
        catch (Exception ex) { Message = "Could not delete: " + ex.Message; }
        finally { IsBusy = false; }
    }
}
