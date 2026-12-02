using System;
using System.Windows.Input;

namespace OPEN_LRD.Desktop.Mvvm
{
    /// <summary>
    /// A synchronous command whose execution logic is delegated.
    /// </summary>
    public class RelayCommand : ICommand
    {
        private readonly Action execute;
        private readonly Func<bool>? canExecute;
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

        /// <summary>
        /// Creates a new command.
        /// </summary>
        /// <param name="execute">The execution logic.</param>
        /// <param name="canExecute">The execution status logic.</param>
        public RelayCommand(Action execute, Func<bool>? canExecute = null)
        {
            this.execute = execute ?? throw new ArgumentNullException(nameof(execute));
            this.canExecute = canExecute;
        }

        /// <summary>Determines whether the command can execute in its current state.</summary>
        public bool CanExecute(object? parameter = null)
        {
            return canExecute?.Invoke() ?? true;
        }

        /// <summary>Executes the command.</summary>
        public void Execute(object? parameter = null)
        {
            if (CanExecute(parameter))
            {
                execute();
            }
        }

        /// <summary>Raises the <see cref="CanExecuteChanged"/> event.</summary>
        public void RaiseCanExecuteChanged()
        {
            canExecuteChanged?.Invoke(this, EventArgs.Empty);
            CommandRequeryHook.Invalidate?.Invoke();
        }
    }

    /// <summary>
    /// A strongly-typed synchronous command whose execution logic is delegated.
    /// </summary>
    /// <typeparam name="T">The parameter type.</typeparam>
    public class RelayCommand<T> : ICommand
    {
        private readonly Action<T?> execute;
        private readonly Predicate<T?>? canExecute;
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

        /// <summary>
        /// Creates a new strongly-typed command.
        /// </summary>
        /// <param name="execute">The execution logic.</param>
        /// <param name="canExecute">The execution status logic.</param>
        public RelayCommand(Action<T?> execute, Predicate<T?>? canExecute = null)
        {
            this.execute = execute ?? throw new ArgumentNullException(nameof(execute));
            this.canExecute = canExecute;
        }

        /// <summary>Determines whether the command can execute with the specified parameter.</summary>
        public bool CanExecute(object? parameter)
        {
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

        /// <summary>Executes the command with the specified parameter.</summary>
        public void Execute(object? parameter)
        {
            if (CanExecute(parameter))
            {
                execute((T?)parameter);
            }
        }

        /// <summary>Raises the <see cref="CanExecuteChanged"/> event.</summary>
        public void RaiseCanExecuteChanged()
        {
            canExecuteChanged?.Invoke(this, EventArgs.Empty);
            CommandRequeryHook.Invalidate?.Invoke();
        }
    }
}
