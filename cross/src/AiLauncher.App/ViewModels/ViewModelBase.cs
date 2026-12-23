using System.Windows.Input;

namespace AiLauncher.App.ViewModels;

public class ViewModelBase : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
    protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new(name));
}

// 精简 RelayCommand：Execute 走真人等价操作（自测只能用 ICommand.Execute，不直接设被测状态）
public sealed class RelayCommand : ICommand
{
    private readonly Action<object> execute;
    private readonly Func<object, bool> canExecute;
    public RelayCommand(Action<object> execute, Func<object, bool> canExecute = null)
    { this.execute = execute; this.canExecute = canExecute; }
    public bool CanExecute(object parameter) => canExecute?.Invoke(parameter) ?? true;
    public void Execute(object parameter) => execute(parameter);
    public event EventHandler CanExecuteChanged;
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
