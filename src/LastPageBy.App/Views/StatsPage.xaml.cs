using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class StatsPage : LoadingPage
{
    public StatsPage(StatsViewModel viewModel) : base(viewModel) => InitializeComponent();
}
