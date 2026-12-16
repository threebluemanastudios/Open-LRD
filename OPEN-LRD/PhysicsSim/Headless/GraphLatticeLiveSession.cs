using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace OPEN_LRD.PhysicsSim.Headless
{
    /// <summary>
    /// Live graph-lattice session: runs the solver on a background task and publishes immutable snapshots
    /// through a bounded ring buffer. Supports pause, single-step, and resume; consumers can read the latest
    /// snapshot or copy buffered history at their own rendering cadence.
    /// </summary>
    public sealed class GraphLatticeLiveSession : IDisposable
    {
        private readonly object sync = new object();
        private readonly GraphLatticeSystem system;
        private readonly ulong seed;
        private readonly double dt;
        private readonly GraphLatticeSnapshot[] ring;
        private int ringStart;
        private int ringCount;
        private Task? workerTask;
        private bool started;
        private bool paused = true;
        private bool cancelRequested;
        private bool disposed;
        private GraphLatticeSnapshot latest;
        private ulong totalPublished = 1;
        private ulong totalDropped;
        private Exception? fault;

        /// <summary>Creates a live session. The initial tick-0 snapshot is published immediately; the session
        /// starts paused until <see cref="Start"/> or <see cref="Resume"/>.</summary>
        /// <param name="system">Solver system. Must not be shared with another live session.</param>
        /// <param name="seed">Run seed recorded in snapshots.</param>
        /// <param name="dt">Time step, finite and positive.</param>
        /// <param name="capacity">Ring-buffer capacity, at least 1. Defaults to 16.</param>
        public GraphLatticeLiveSession(GraphLatticeSystem system, ulong seed, double dt, int capacity = 16)
        {
            this.system = system ?? throw new ArgumentNullException(nameof(system));
            this.seed = seed;
            if (!double.IsFinite(dt) || dt <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(dt), "Time step must be finite and positive.");
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be at least 1.");
            this.dt = dt;
            ring = new GraphLatticeSnapshot[capacity];
            latest = system.CreateSnapshot(seed);
            ring[0] = latest;
            ringCount = 1;
        }

        /// <summary>Ring-buffer capacity.</summary>
        public int Capacity => ring.Length;

        /// <summary>True while the background worker is paused or not yet started.</summary>
        public bool IsPaused
        {
            get { lock (sync) return paused; }
        }

        /// <summary>True once the background worker has been started.</summary>
        public bool IsStarted
        {
            get { lock (sync) return started; }
        }

        /// <summary>Number of snapshots published since construction, including the initial tick-0 snapshot.</summary>
        public ulong TotalPublished
        {
            get { lock (sync) return totalPublished; }
        }

        /// <summary>Number of oldest snapshots overwritten because the bounded ring buffer was full.</summary>
        public ulong TotalDropped
        {
            get { lock (sync) return totalDropped; }
        }

        /// <summary>Exception captured from the background worker, or null when healthy.</summary>
        public Exception? Fault
        {
            get { lock (sync) return fault; }
        }

        /// <summary>Most recently published snapshot.</summary>
        public GraphLatticeSnapshot LatestSnapshot
        {
            get { lock (sync) return latest; }
        }

        /// <summary>Starts the background solver task running.</summary>
        public void Start()
        {
            lock (sync)
            {
                ThrowIfDisposed();
                if (started) return;
                started = true;
                paused = false;
                Monitor.PulseAll(sync);
                workerTask ??= Task.Run(Worker);
            }
        }

        /// <summary>Pauses the solver before further ticks run.</summary>
        public void Pause()
        {
            lock (sync)
            {
                ThrowIfDisposed();
                paused = true;
            }
        }

        /// <summary>Resumes a paused solver, starting the background worker if needed.</summary>
        public void Resume()
        {
            lock (sync)
            {
                ThrowIfDisposed();
                if (!started)
                {
                    started = true;
                    workerTask ??= Task.Run(Worker);
                }
                paused = false;
                Monitor.PulseAll(sync);
            }
        }

        /// <summary>Advances the solver by exactly one tick while paused and publishes the resulting snapshot.</summary>
        /// <returns>The newly published snapshot.</returns>
        /// <exception cref="InvalidOperationException">The session is not paused.</exception>
        public GraphLatticeSnapshot StepOnce()
        {
            lock (sync)
            {
                ThrowIfDisposed();
                if (!paused) throw new InvalidOperationException("Pause the live session before calling StepOnce.");
                StepAndPublishLocked();
                return latest;
            }
        }

        /// <summary>Copies buffered snapshots from oldest to newest without clearing the ring.</summary>
        /// <returns>A new array of snapshots.</returns>
        public GraphLatticeSnapshot[] CopyBufferedSnapshots()
        {
            lock (sync)
            {
                GraphLatticeSnapshot[] copy = new GraphLatticeSnapshot[ringCount];
                for (int i = 0; i < ringCount; i++)
                    copy[i] = ring[(ringStart + i) % ring.Length];
                return copy;
            }
        }

        /// <summary>Stops the background task and releases the session.</summary>
        public void Dispose()
        {
            Task? task;
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                cancelRequested = true;
                Monitor.PulseAll(sync);
                task = workerTask;
            }
            if (task is null) return;
            try
            {
                task.Wait(5000);
            }
            catch (AggregateException) { }
        }

        private void Worker()
        {
            try
            {
                while (true)
                {
                    lock (sync)
                    {
                        while (!cancelRequested && (paused || !started)) Monitor.Wait(sync);
                        if (cancelRequested) return;
                        StepAndPublishLocked();
                    }
                }
            }
            catch (Exception ex)
            {
                lock (sync) fault = ex;
            }
        }

        private void StepAndPublishLocked()
        {
            system.Step(dt);
            GraphLatticeSnapshot snapshot = system.CreateSnapshot(seed);
            latest = snapshot;
            if (ringCount < ring.Length)
            {
                ring[(ringStart + ringCount) % ring.Length] = snapshot;
                ringCount++;
            }
            else
            {
                ring[ringStart] = snapshot;
                ringStart = (ringStart + 1) % ring.Length;
                totalDropped++;
            }
            totalPublished++;
        }

        private void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException(nameof(GraphLatticeLiveSession));
        }
    }
}
