using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Mvvm;

namespace OPEN_LRD.Desktop.Tests.MvvmTests
{
    public static class AsyncRelayCommandTests
    {
        public static void RunAll()
        {
            TestHarness.Run("AsyncRelayCommand executes and updates IsRunning", ExecutesAndUpdatesIsRunning);
            TestHarness.Run("AsyncRelayCommand supports cancellation", SupportsCancellation);
            TestHarness.Run("AsyncRelayCommand captures execution exceptions", CapturesExecutionExceptions);
            TestHarness.Run("AsyncRelayCommand generic executes with typed parameter", GenericAsyncExecutes);
        }

        private static void ExecutesAndUpdatesIsRunning()
        {
            var runningStates = new List<bool>();
            var tcs = new TaskCompletionSource();

            var command = new AsyncRelayCommand(async _ =>
            {
                await tcs.Task;
            });

            command.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AsyncRelayCommand.IsRunning))
                {
                    runningStates.Add(command.IsRunning);
                }
            };

            TestHarness.Assert(!command.IsRunning, "Command should not be running initially.");
            TestHarness.Assert(command.CanExecute(), "Command should be executable initially.");

            Task execTask = command.ExecuteAsync();

            TestHarness.Assert(command.IsRunning, "Command should be running during execution.");
            TestHarness.Assert(!command.CanExecute(), "Command should prevent re-entrant execution.");
            TestHarness.Assert(command.CancelCommand.CanExecute(null), "Cancel command should be enabled while running.");

            tcs.SetResult();
            execTask.GetAwaiter().GetResult();

            TestHarness.Assert(!command.IsRunning, "Command should not be running after completion.");
            TestHarness.Assert(command.CanExecute(), "Command should be executable after completion.");
            TestHarness.Assert(!command.CancelCommand.CanExecute(null), "Cancel command should be disabled when idle.");

            TestHarness.AssertEqual(2, runningStates.Count, "IsRunning should have transitioned twice (true, false).");
            TestHarness.AssertEqual(true, runningStates[0], "First transition should be true.");
            TestHarness.AssertEqual(false, runningStates[1], "Second transition should be false.");
        }

        private static void SupportsCancellation()
        {
            var cancelled = false;
            var tcs = new TaskCompletionSource();

            var command = new AsyncRelayCommand(async ct =>
            {
                using (ct.Register(() =>
                {
                    cancelled = true;
                    tcs.TrySetResult();
                }))
                {
                    await tcs.Task;
                }
            });

            Task execTask = command.ExecuteAsync();
            TestHarness.Assert(command.IsRunning, "Command should be running.");

            command.Cancel();
            execTask.GetAwaiter().GetResult();

            TestHarness.Assert(cancelled, "CancellationToken should have been marked cancelled.");
            TestHarness.Assert(!command.IsRunning, "Command should reset IsRunning on cancellation.");
        }

        private static void CapturesExecutionExceptions()
        {
            var command = new AsyncRelayCommand(_ => throw new InvalidOperationException("Simulated failure"));

            command.ExecuteAsync().GetAwaiter().GetResult();

            TestHarness.AssertNotNull(command.ExecutionException, "ExecutionException should be populated on failure.");
            TestHarness.Assert(command.ExecutionException is InvalidOperationException, "Exception should be InvalidOperationException.");
            TestHarness.AssertEqual("Simulated failure", command.ExecutionException!.Message, "Exception message should match.");
            TestHarness.Assert(!command.IsRunning, "IsRunning should reset even on failure.");
        }

        private static void GenericAsyncExecutes()
        {
            string? captured = null;
            var command = new AsyncRelayCommand<string>((param, _) =>
            {
                captured = param;
                return Task.CompletedTask;
            });

            command.ExecuteAsync("generic-arg").GetAwaiter().GetResult();
            TestHarness.AssertEqual("generic-arg", captured, "Generic async command should receive parameter.");
        }
    }
}
