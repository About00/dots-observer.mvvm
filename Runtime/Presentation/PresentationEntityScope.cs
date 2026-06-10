using System;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace DotsObserver.MVVM
{
    public sealed class PresentationEntityScope<T> : IPresentationEntityScope where T : unmanaged, IComponentData
    {
        private EntityObserver<T> _observer;
        private bool _disposed;
        private bool _isEnabled = true;
        private ObserverPresentationSystem _system;
        private IBatchManager<T> _batchManager;
        private bool _isFallback;

        public event ComponentCreatedHandler<T> OnCreated;
        public event ComponentChangedHandler<T> OnChanged;
        public event ComponentDestroyedHandler<T> OnDestroyed;
        public event ComponentEnabledHandler<T> OnEnabled;
        public event ComponentDisabledHandler<T> OnDisabled;

        public Entity WatchedEntity { get; private set; }
        public bool IsEnabled => _isEnabled;
        internal EntityObserver<T> Observer => _observer;
        internal bool IsFallback => _isFallback;

        public static PresentationEntityScope<T> Create(World world, Entity entity, in ObserverConfig config)
        {
            var sys = ObserverPresentationSystem.GetOrCreate(world);
            if (sys == null)
                throw new ArgumentException("[DotsObserver] World is not created.", nameof(world));

            var scope = new PresentationEntityScope<T>();
            scope._system = sys;
            scope.WatchedEntity = entity;
            scope._observer = new EntityObserver<T>();
            scope._observer.OnCreate(sys, in config, entity);

            if (config.ExecutionMode == ObserverExecutionMode.BurstJob)
            {
                scope._batchManager = BatchRegistry.GetOrCreateComponentBatch<T>();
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

        public static PresentationEntityScope<T> Create(World world, EntityQuery customQuery,
            in ObserverConfig config, Entity watchedEntity = default)
        {
            var sys = ObserverPresentationSystem.GetOrCreate(world);
            if (sys == null)
                throw new ArgumentException("[DotsObserver] World is not created.", nameof(world));

            var scope = new PresentationEntityScope<T>();
            scope._system = sys;
            scope.WatchedEntity = watchedEntity;
            scope._observer = new EntityObserver<T>();
            scope._observer.OnCreate(sys, in config, customQuery, watchedEntity);

            // Custom query нельзя батчить (уникальные фильтры)
            sys.Register(scope);
            scope._isFallback = true;
            return scope;
        }

        public static PresentationEntityScope<T> CreateWildcard(World world, in ObserverConfig config)
        {
            return Create(world, Entity.Null, in config);
        }

        public void Update(SystemBase system)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(PresentationEntityScope<T>), "[DotsObserver] Scope already disposed.");
            if (!_isEnabled) return;
            _observer.Update(system);
        }

        public JobHandle ScheduleUpdate(SystemBase system, JobHandle inputDep)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(PresentationEntityScope<T>),
                    "[DotsObserver] Scope already disposed.");
            if (!_isEnabled) return inputDep;
            if (_isFallback) return _observer.ScheduleUpdate(system, inputDep);
            return inputDep; // batch обновляется централизованно
        }

        public void Flush(SystemBase system, Allocator allocator = Allocator.Temp)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(PresentationEntityScope<T>), "[DotsObserver] Scope already disposed.");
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
                            OnCreated?.Invoke(evt.Entity, evt.NewValue); 
                            break;
                        case ChangeEventType.Changed:   
                            OnChanged?.Invoke(evt.Entity, evt.PreviousValue, evt.NewValue); 
                            break;
                        case ChangeEventType.Destroyed: 
                            OnDestroyed?.Invoke(evt.Entity, evt.PreviousValue); 
                            break;
                        case ChangeEventType.Enabled:   
                            OnEnabled?.Invoke(evt.Entity, evt.NewValue); 
                            break;
                        case ChangeEventType.Disabled:  
                            OnDisabled?.Invoke(evt.Entity, evt.PreviousValue); 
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
            if (_disposed) throw new ObjectDisposedException(nameof(PresentationEntityScope<T>), "[DotsObserver] Scope already disposed.");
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