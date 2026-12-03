using System.Windows.Input;
using NexOrderDesk.Core;
using NexOrderDesk.Models;
namespace NexOrderDesk.ViewModels;

public partial class OrderViewModel
{
    // ===================================================================== v0.4 declined banner (Marketing)
    private bool _bannerHidden;
    private ICommand? _hideBannerCmd;

    /// <summary>A declined order shows a large red banner on the sheet with the reason, until it is sent again.</summary>
    public bool ShowDeclineBanner => IsMarketingSheet && _cloudStatus == "declined" && !_bannerHidden;
    public bool IsFinanceDecline => _declineReason.StartsWith("Finance:", StringComparison.OrdinalIgnoreCase);
    public string DeclinedByText => IsFinanceDecline ? "DECLINED BY FINANCE CHECKING" : "DECLINED BY THE ORDER CLERK";
    public string DeclineReasonText => IsFinanceDecline ? _declineReason["Finance:".Length..].Trim() : _declineReason;
    public string DeclineHelpText => IsEditable
        ? "Correct the order below (PAYS for prices and payments), then press Submit to send it again."
        : "Press Edit, correct the order, then press Submit to send it again.";
    public ICommand HideBannerCommand => _hideBannerCmd ??= new RelayCommand(_ => { _bannerHidden = true; OnPropertyChanged(nameof(ShowDeclineBanner)); });

    // ===================================================================== v0.4 one picture fills both picture areas
    private bool _imagesWired;

    private void EnsureImages()
    {
        if (_imagesWired) return;
        _imagesWired = true;
        FrontImages.Items.CollectionChanged += (_, _) => RaiseImageLayout();
        BackImages.Items.CollectionChanged += (_, _) => RaiseImageLayout();
    }

    /// <summary>On a submitted / printed sheet with only one of the two picture areas used, that picture spreads over both
    /// (scaled with its proportions). While editing both upload areas stay, so a second picture can still be added.</summary>
    public CanvasDoc? SingleImageDoc
    {
        get
        {
            EnsureImages();
            if (IsEditable) return null;
            bool front = FrontImages.HasContent, back = BackImages.HasContent;
            return front && !back ? FrontImages : back && !front ? BackImages : null;
        }
    }
    public bool ShowSingleImage => SingleImageDoc != null;
    public bool ShowImagePair => SingleImageDoc == null;

    private void RaiseImageLayout()
    {
        OnPropertyChanged(nameof(SingleImageDoc)); OnPropertyChanged(nameof(ShowSingleImage)); OnPropertyChanged(nameof(ShowImagePair));
        OnPropertyChanged(nameof(DeclineHelpText));
    }
}
