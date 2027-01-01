using System;
using Pixeller.ViewModels;

namespace Pixeller.AppServices.Shell;

public sealed class NavigationService()
{
    private MainWindowVM _mainWindowVM = null!;
    public void Initialize(MainWindowVM mainWindowVM) => _mainWindowVM = mainWindowVM;
    public void NavigateTo(object vm)
    {
        var previous = _mainWindowVM.CurrentView;
        _mainWindowVM.CurrentView = vm;

        if (!ReferenceEquals(previous, vm) && previous is IDisposable disposable)
            disposable.Dispose();
    }

    public IObservable<object> WhenCurrentViewChanges() => _mainWindowVM.WhenAnyValue(vm => vm.CurrentView);
    public object GetViewModel() => _mainWindowVM.CurrentView;
}
