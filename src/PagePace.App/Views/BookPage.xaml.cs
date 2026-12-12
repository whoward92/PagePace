using PagePace.App.ViewModels;

namespace PagePace.App.Views;

public sealed partial class BookPage : LoadingPage
{
    public BookPage(BookViewModel viewModel) : base(viewModel) => InitializeComponent();
}
