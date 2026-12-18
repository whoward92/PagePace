using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class FindBookPage : LoadingPage
{
    private readonly FindBookViewModel _viewModel;

    public FindBookPage(FindBookViewModel viewModel) : base(viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.Leave();
    }
}
