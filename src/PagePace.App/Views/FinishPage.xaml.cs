using PagePace.App.ViewModels;

namespace PagePace.App.Views;

public sealed partial class FinishPage : LoadingPage
{
    public FinishPage(FinishViewModel viewModel) : base(viewModel) => InitializeComponent();
}
