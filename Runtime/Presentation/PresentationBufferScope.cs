using System;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace DotsObserver.MVVM
{
    public sealed class PresentationBufferScope<T> : IPresentationEntityScope where T : unmanaged, IBufferElementData
    {
        private BufferObserver<T> _observer;
        private bool _disposed;
        private bool _isEnabled = true;
        private ObserverPresentationSystem _system;
        private ObserverBufferBatchManager<T> _batchManager;
        private bool _isFallback;

        public event BufferCreatedHandler<T> OnBufferCreated;
        public event BufferChangedHandler<T> OnBufferChanged;
        public event BufferDestroyedHandler<T> OnBufferDestroyed;

        public Entity WatchedEntity { get; private set; }
        public bool IsEnabled => _isEnabled;
        internal BufferObserver<T> Observer => _observer;
        internal bool IsFallback => _isFallback;

        public static PresentationBufferScope<T> Create(World world, Entity entity, in ObserverConfig config)
        {
            var sys = ObserverPresentationSystem.GetOrCreate(world);
            if (sys == null)
                throw new ArgumentException("[DotsObserver] World is not created.", nameof(world));

            var scope = new PresentationBufferScope<T>();
            scope._system = sys;
            scope.WatchedEntity = entity;
            scope._observer = new BufferObserver<T>();
            scope._observer.OnCreate(sys, in config, entity);

            if (config.ExecutionMode == ObserverExecutionMode.BurstJob)
            {
                scope._batchManager = BatchRegistry.GetOrCreateBufferBatch<T>();
                scope._batchManager.Add(scope);
                scope._isFallback = false;
            }
            else
            {
                sys.Register(scope);
                scope._isFallback = true;
            }
            return scope;
        }

        public static PresentationBufferScope<T> CreateWildcard(World world, in ObserverConfig config)
        {
            return Create(world, Entity.Null, in config);
        }

        public void Update(SystemBase system)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(PresentationBufferScope<T>), "[DotsObserver] Scope already disposed.");
            if (!_isEnabled) return;
            _observer.Update(system);
        }

        public JobHandle ScheduleUpdate(SystemBase system, JobHandle inputDep)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(PresentationBufferScope<T>),
                    "[DotsObserver] Scope already disposed.");
            if (!_isEnabled) return inputDep;
            if (_isFallback) return _observer.ScheduleUpdate(system, inputDep);
            return inputDep;
        }

        public void Flush(SystemBase system, Allocator allocator = Allocator.Temp)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(PresentationBufferScope<T>), "[DotsObserver] Scope already disposed.");
            if (!_isEnabled) return;
            system.CheckedStateRef.Dependency.Complete();
            FlushInternal(system, allocator);
        }

        internal void FlushInternal(SystemBase system, Allocator allocator)
        {
            var events = _observer.FlushEvents(allocator);
            try
            {
                for (int i = 0; i < events.Length; i++)
                {
                    var evt = events[i];
                    switch (evt.Type)
                    {
                        case ChangeEventType.Created:   
                            OnBufferCreated?.Invoke(evt.Entity); 
                            break;
                        case ChangeEventType.Changed:   
                            OnBufferChanged?.Invoke(evt.Entity); 
                            break;
                        case ChangeEventType.Destroyed: 
                            OnBufferDestroyed?.Invoke(evt.Entity); 
                            break;
                    }
                }
            }
            finally
            {
                if (events.IsCreated) events.Dispose();
            }
        }

        public void UpdateAndFlush(SystemBase system, Allocator allocator = Allocator.Temp)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(PresentationBufferScope<T>), "[DotsObserver] Scope already disposed.");
            Update(system);
            Flush(system, allocator);
        }

        public void Enable()
        {
            _isEnabled = true;
            _observer.SetEnabled(true);
        }

        public void Disable()
        {
            _isEnabled = false;
            _observer.SetEnabled(false);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_isFallback)
                _system?.Unregister(this);
            else
                _batchManager?.Remove(this);

            _observer.Dispose();
        }
    }
}