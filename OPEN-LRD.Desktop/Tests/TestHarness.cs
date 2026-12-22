using System;
using System.Collections.Generic;
using System.Threading;

namespace OPEN_LRD.Desktop.Tests
{
    public static class TestHarness
    {
        public static int Passed { get; private set; }
        public static int Failed { get; private set; }

        /// <summary>
        /// Per-test watchdog in seconds. A hung test terminates the process with exit code 1 instead of
        /// blocking the run forever. Override with OPEN_LRD_TEST_TIMEOUT_SECONDS.
        /// </summary>
        public static int TimeoutSeconds { get; } = ReadTimeoutSeconds();

        private static int ReadTimeoutSeconds()
        {
            string? text = Environment.GetEnvironmentVariable("OPEN_LRD_TEST_TIMEOUT_SECONDS");
            return int.TryParse(text, out int seconds) && seconds > 0 ? seconds : 300;
        }

        public static void Reset()
        {
            Passed = 0;
            Failed = 0;
        }

        public static void Run(string testName, Action testAction)
        {
            using var watchdog = new Timer(_ =>
            {
                Console.WriteLine($"FAIL {testName}: timed out after {TimeoutSeconds} s");
                Console.Out.Flush();
                Environment.Exit(1);
            }, null, TimeSpan.FromSeconds(TimeoutSeconds), Timeout.InfiniteTimeSpan);
            try
            {
                testAction();
                Passed++;
                Console.WriteLine($"PASS {testName}");
            }
            catch (Exception ex)
            {
                Failed++;
                Console.WriteLine($"FAIL {testName}: {ex.Message}");
                Console.WriteLine(ex.StackTrace);
            }
            finally
            {
                watchdog.Change(Timeout.Infinite, Timeout.Infinite);
            }
        }

        /// <summary>Runs an async command to completion and fails the test if the command stored an exception.</summary>
        public static void RunCommand(Mvvm.AsyncRelayCommand command)
        {
            ArgumentNullException.ThrowIfNull(command);
            command.ExecuteAsync().GetAwaiter().GetResult();
            if (command.ExecutionException is not null)
            {
                throw new InvalidOperationException(
                    $"Command failed: {command.ExecutionException.Message}", command.ExecutionException);
            }
        }

        public static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException($"Assertion failed: {message}");
            }
        }

        public static void AssertEqual<T>(T expected, T actual, string message)
        {
            // EqualityComparer<double> treats NaN == NaN as equal, which would hide numerical bugs.
            if (IsNaN(expected) || IsNaN(actual))
            {
                throw new InvalidOperationException(
                    $"Assertion failed: {message}. Expected: '{expected}', Actual: '{actual}' (NaN never equals anything)");
            }
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"Assertion failed: {message}. Expected: '{expected}', Actual: '{actual}'");
            }
        }

        /// <summary>Compares two finite doubles with a relative tolerance (NaN and infinities must match exactly).</summary>
        public static void AssertEqual(double expected, double actual, string message, double tolerance)
        {
            if (!double.IsFinite(expected) || !double.IsFinite(actual))
            {
                AssertEqual<double>(expected, actual, message);
                return;
            }
            if (Math.Abs(expected - actual) > tolerance * Math.Max(1.0, Math.Abs(expected)))
            {
                throw new InvalidOperationException(
                    $"Assertion failed: {message}. Expected: '{expected}' +/- {tolerance}, Actual: '{actual}'");
            }
        }

        private static bool IsNaN<T>(T value) => value switch
        {
            double d => double.IsNaN(d),
            float f => float.IsNaN(f),
            _ => false
        };

        public static void AssertNull(object? obj, string message)
        {
            if (obj is not null)
            {
                throw new InvalidOperationException($"Assertion failed: {message}. Expected null, but was: '{obj}'");
            }
        }

        public static void AssertNotNull(object? obj, string message)
        {
            if (obj is null)
            {
                throw new InvalidOperationException($"Assertion failed: {message}. Expected not-null, but was null.");
            }
        }

        public static void AssertThrows<TException>(Action action, string message) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return; // Expected
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Assertion failed: {message}. Expected exception {typeof(TException).Name}, but caught {ex.GetType().Name}: {ex.Message}");
            }

            throw new InvalidOperationException($"Assertion failed: {message}. Expected exception {typeof(TException).Name}, but no exception was thrown.");
        }
    }
}
