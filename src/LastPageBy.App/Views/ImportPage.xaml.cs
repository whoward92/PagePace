using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class ImportPage : LoadingPage
{
    public ImportPage(ImportViewModel viewModel) : base(viewModel) => InitializeComponent();
}
