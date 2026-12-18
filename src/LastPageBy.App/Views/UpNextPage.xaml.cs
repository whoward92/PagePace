using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class UpNextPage : LoadingPage
{
    private readonly UpNextViewModel _viewModel;

    public UpNextPage(UpNextViewModel viewModel) : base(viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
    }

    private void OnReorderCompleted(object? sender, EventArgs e) => _viewModel.SaveOrderCommand.Execute(null);
}
