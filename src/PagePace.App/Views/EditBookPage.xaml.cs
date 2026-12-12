using PagePace.App.ViewModels;

namespace PagePace.App.Views;

public sealed partial class EditBookPage : LoadingPage
{
    private readonly EditBookViewModel _viewModel;

    public EditBookPage(EditBookViewModel viewModel) : base(viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
    }

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);

        // The photo picker hides this page without leaving it. Only clean up once it has really gone.
        if (!Navigation.NavigationStack.Contains(this))
            _viewModel.DiscardUnusedCovers();
    }
}
