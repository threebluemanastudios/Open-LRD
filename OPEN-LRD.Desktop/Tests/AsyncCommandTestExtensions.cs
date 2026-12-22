using System;
using OPEN_LRD.Desktop.Mvvm;

namespace OPEN_LRD.Desktop.Tests
{
    /// <summary>
    /// <see cref="AsyncRelayCommand"/> stores exceptions in <c>ExecutionException</c> instead of throwing, so a
    /// test that only awaits the command passes even when the command failed. This helper rethrows the stored
    /// exception so a failed command fails the test.
    /// </summary>
    internal static class AsyncCommandTestExtensions
    {
        internal static void ExecuteOrThrow(this AsyncRelayCommand command)
        {
            ArgumentNullException.ThrowIfNull(command);
            command.ExecuteAsync().GetAwaiter().GetResult();
            if (command.ExecutionException is not null)
            {
                throw new InvalidOperationException(
                    $"Command failed: {command.ExecutionException.Message}", command.ExecutionException);
            }
        }
    }
}
