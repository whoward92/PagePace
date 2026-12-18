using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class FinishPage : LoadingPage
{
    public FinishPage(FinishViewModel viewModel) : base(viewModel) => InitializeComponent();
}
