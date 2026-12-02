using System;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.Tests.Mocks
{
    public class ImmediateDispatcherService : IDispatcherService
    {
        public void Invoke(Action action)
        {
            action();
        }

        public Task InvokeAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        public Task<T> InvokeAsync<T>(Func<T> func)
        {
            return Task.FromResult(func());
        }
    }
}
