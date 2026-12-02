using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace OPEN_LRD.Desktop.Mvvm
{
    /// <summary>
    /// Base class for objects providing property change notifications.
    /// </summary>
    public abstract class ObservableObject : INotifyPropertyChanged, INotifyPropertyChanging
    {
        /// <summary>Occurs when a property value changes.</summary>
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>Occurs before a property value changes.</summary>
        public event PropertyChangingEventHandler? PropertyChanging;

        /// <summary>
        /// Compares the current and new values of a field. If different, raises property changing,
        /// updates the backing field, and raises property changed.
        /// </summary>
        /// <typeparam name="T">The type of the property.</typeparam>
        /// <param name="field">The backing field reference.</param>
        /// <param name="newValue">The incoming value.</param>
        /// <param name="propertyName">The name of the property.</param>
        /// <returns>True if the value changed; otherwise false.</returns>
        protected bool SetProperty<T>(ref T field, T newValue, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, newValue))
            {
                return false;
            }

            OnPropertyChanging(propertyName);
            field = newValue;
            OnPropertyChanged(propertyName);
            return true;
        }

        /// <summary>Raises the <see cref="PropertyChanging"/> event.</summary>
        /// <param name="propertyName">The name of the property changing.</param>
        protected virtual void OnPropertyChanging([CallerMemberName] string? propertyName = null)
        {
            PropertyChanging?.Invoke(this, new PropertyChangingEventArgs(propertyName));
        }

        /// <summary>Raises the <see cref="PropertyChanged"/> event.</summary>
        /// <param name="propertyName">The name of the property that changed.</param>
        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
