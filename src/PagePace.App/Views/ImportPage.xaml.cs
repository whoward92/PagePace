using PagePace.App.ViewModels;

namespace PagePace.App.Views;

public sealed partial class ImportPage : LoadingPage
{
    public ImportPage(ImportViewModel viewModel) : base(viewModel) => InitializeComponent();
}
