using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace OPEN_LRD.Desktop.Mvvm
{
    /// <summary>
    /// An asynchronous command that supports cancellation and reports running status.
    /// </summary>
    public class AsyncRelayCommand : ICommand, INotifyPropertyChanged
    {
        private readonly Func<CancellationToken, Task> execute;
        private readonly Func<bool>? canExecute;
        private CancellationTokenSource? cts;
        private bool isRunning;
        private Exception? executionException;
        private EventHandler? canExecuteChanged;

        /// <summary>Occurs when changes happen that affect whether or not the command should execute.</summary>
        public event EventHandler? CanExecuteChanged
        {
            add
            {
                canExecuteChanged += value;
                if (value is not null)
                {
                    CommandRequeryHook.Subscribe?.Invoke(value);
                }
            }
            remove
            {
                canExecuteChanged -= value;
                if (value is not null)
                {
                    CommandRequeryHook.Unsubscribe?.Invoke(value);
                }
            }
        }

        /// <summary>Occurs when a property value changes.</summary>
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>Gets a command that cancels the currently running execution.</summary>
        public ICommand CancelCommand { get; }

        /// <summary>Gets whether the asynchronous command is actively executing.</summary>
        public bool IsRunning
        {
            get => isRunning;
            private set
            {
                if (isRunning != value)
                {
                    isRunning = value;
                    OnPropertyChanged();
                    RaiseCanExecuteChanged();
                    ((RelayCommand)CancelCommand).RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the exception encountered during the last execution, if any.</summary>
        public Exception? ExecutionException
        {
            get => executionException;
            private set
            {
                if (executionException != value)
                {
                    executionException = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>Creates a new asynchronous command.</summary>
        /// <param name="execute">The asynchronous execution delegate taking a cancellation token.</param>
        /// <param name="canExecute">The execution condition delegate.</param>
        public AsyncRelayCommand(Func<CancellationToken, Task> execute, Func<bool>? canExecute = null)
        {
            this.execute = execute ?? throw new ArgumentNullException(nameof(execute));
            this.canExecute = canExecute;
            CancelCommand = new RelayCommand(Cancel, () => IsRunning);
        }

        /// <summary>Creates a new parameterless asynchronous command.</summary>
        public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null)
            : this(_ => execute(), canExecute)
        {
        }

        /// <summary>Determines whether the command can execute.</summary>
        public bool CanExecute(object? parameter = null)
        {
            return !IsRunning && (canExecute?.Invoke() ?? true);
        }

        /// <summary>Executes the asynchronous command.</summary>
        public async void Execute(object? parameter = null)
        {
            await ExecuteAsync();
        }

        /// <summary>Executes the command asynchronously with complete task monitoring.</summary>
        public async Task ExecuteAsync()
        {
            if (!CanExecute())
            {
                return;
            }

            IsRunning = true;
            ExecutionException = null;
            cts = new CancellationTokenSource();

            try
            {
                await execute(cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Clean cancellation
            }
            catch (Exception ex)
            {
                ExecutionException = ex;
            }
            finally
            {
                cts.Dispose();
                cts = null;
                IsRunning = false;
            }
        }

        /// <summary>Requests cancellation of the running execution.</summary>
        public void Cancel()
        {
            if (IsRunning && cts is not null && !cts.IsCancellationRequested)
            {
                cts.Cancel();
            }
        }

        /// <summary>Raises the <see cref="CanExecuteChanged"/> event.</summary>
        public void RaiseCanExecuteChanged()
        {
            canExecuteChanged?.Invoke(this, EventArgs.Empty);
            CommandRequeryHook.Invalidate?.Invoke();
        }

        /// <summary>Raises the <see cref="PropertyChanged"/> event.</summary>
        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    /// <summary>
    /// A strongly-typed asynchronous command that supports cancellation and reports running status.
    /// </summary>
    /// <typeparam name="T">The parameter type.</typeparam>
    public class AsyncRelayCommand<T> : ICommand, INotifyPropertyChanged
    {
        private readonly Func<T?, CancellationToken, Task> execute;
        private readonly Predicate<T?>? canExecute;
        private CancellationTokenSource? cts;
        private bool isRunning;
        private Exception? executionException;
        private EventHandler? canExecuteChanged;

        /// <summary>Occurs when changes happen that affect whether or not the command should execute.</summary>
        public event EventHandler? CanExecuteChanged
        {
            add
            {
                canExecuteChanged += value;
                if (value is not null)
                {
                    CommandRequeryHook.Subscribe?.Invoke(value);
                }
            }
            remove
            {
                canExecuteChanged -= value;
                if (value is not null)
                {
                    CommandRequeryHook.Unsubscribe?.Invoke(value);
                }
            }
        }

        /// <summary>Occurs when a property value changes.</summary>
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>Gets a command that cancels the currently running execution.</summary>
        public ICommand CancelCommand { get; }

        /// <summary>Gets whether the asynchronous command is actively executing.</summary>
        public bool IsRunning
        {
            get => isRunning;
            private set
            {
                if (isRunning != value)
                {
                    isRunning = value;
                    OnPropertyChanged();
                    RaiseCanExecuteChanged();
                    ((RelayCommand)CancelCommand).RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the exception encountered during the last execution, if any.</summary>
        public Exception? ExecutionException
        {
            get => executionException;
            private set
            {
                if (executionException != value)
                {
                    executionException = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>Creates a new strongly-typed asynchronous command.</summary>
        public AsyncRelayCommand(Func<T?, CancellationToken, Task> execute, Predicate<T?>? canExecute = null)
        {
            this.execute = execute ?? throw new ArgumentNullException(nameof(execute));
            this.canExecute = canExecute;
            CancelCommand = new RelayCommand(Cancel, () => IsRunning);
        }

        /// <summary>Determines whether the command can execute with the specified parameter.</summary>
        public bool CanExecute(object? parameter)
        {
            if (IsRunning)
            {
                return false;
            }

            if (parameter is null && typeof(T).IsValueType && Nullable.GetUnderlyingType(typeof(T)) is null)
            {
                return canExecute?.Invoke(default) ?? true;
            }

            if (parameter is null || parameter is T)
            {
                return canExecute?.Invoke((T?)parameter) ?? true;
            }

            return false;
        }

        /// <summary>Executes the command asynchronously.</summary>
        public async void Execute(object? parameter)
        {
            await ExecuteAsync(parameter is T val ? val : default);
        }

        /// <summary>Executes the command asynchronously with complete task monitoring.</summary>
        public async Task ExecuteAsync(T? parameter)
        {
            if (!CanExecute(parameter))
            {
                return;
            }

            IsRunning = true;
            ExecutionException = null;
            cts = new CancellationTokenSource();

            try
            {
                await execute(parameter, cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Clean cancellation
            }
            catch (Exception ex)
            {
                ExecutionException = ex;
            }
            finally
            {
                cts.Dispose();
                cts = null;
                IsRunning = false;
            }
        }

        /// <summary>Requests cancellation of the running execution.</summary>
        public void Cancel()
        {
            if (IsRunning && cts is not null && !cts.IsCancellationRequested)
            {
                cts.Cancel();
            }
        }

        /// <summary>Raises the <see cref="CanExecuteChanged"/> event.</summary>
        public void RaiseCanExecuteChanged()
        {
            canExecuteChanged?.Invoke(this, EventArgs.Empty);
            CommandRequeryHook.Invalidate?.Invoke();
        }

        /// <summary>Raises the <see cref="PropertyChanged"/> event.</summary>
        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
