using PagePace.App.ViewModels;

namespace PagePace.App.Views;

public sealed partial class StatsPage : LoadingPage
{
    public StatsPage(StatsViewModel viewModel) : base(viewModel) => InitializeComponent();
}
