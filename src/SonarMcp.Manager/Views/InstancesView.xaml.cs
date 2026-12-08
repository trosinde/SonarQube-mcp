using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SonarMcp.Manager.Core.ViewModels;

namespace SonarMcp.Manager.Views;

public partial class InstancesView : UserControl
{
    private InstancesViewModel? _vm;

    public InstancesView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelChanged;
        }

        _vm = DataContext as InstancesViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelChanged;
        }

        TokenBox.Clear();
    }

    // The token never travels through a binding: it goes from the PasswordBox into the view model and
    // the box is cleared as soon as the view model drops it (after save or on another selection).
    private void OnTokenChanged(object sender, RoutedEventArgs e)
    {
        if (_vm is not null && _vm.NewToken != TokenBox.Password)
        {
            _vm.NewToken = TokenBox.Password;
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InstancesViewModel.NewToken) or nameof(InstancesViewModel.ReplacingToken)
            && _vm is not null && _vm.NewToken.Length == 0 && TokenBox.Password.Length > 0)
        {
            TokenBox.Clear();
        }
    }
}
