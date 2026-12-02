using System;
using System.Threading.Tasks;

namespace OPEN_LRD.Desktop.Services
{
    /// <summary>
    /// Marshals actions to the UI thread.
    /// </summary>
    public interface IDispatcherService
    {
        /// <summary>Executes the specified action synchronously on the UI thread.</summary>
        void Invoke(Action action);

        /// <summary>Executes the specified action asynchronously on the UI thread.</summary>
        Task InvokeAsync(Action action);

        /// <summary>Executes the specified function asynchronously on the UI thread and returns the result.</summary>
        Task<T> InvokeAsync<T>(Func<T> func);
    }
}
