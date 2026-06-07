using Unity.Collections;
using Unity.Entities;

namespace DotsObserver.MVVM
{
    public sealed class PresentationEntityScope<T> : IPresentationEntityScope where T : unmanaged, IComponentData
    {
        private EntityObserver<T> _observer;
        private bool _disposed;
        private ObserverPresentationSystem _system;

        public event ComponentCreatedHandler<T> OnCreated;
        public event ComponentChangedHandler<T> OnChanged;
        public event ComponentDestroyedHandler<T> OnDestroyed;
        public event ComponentEnabledHandler<T> OnEnabled;
        public event ComponentDisabledHandler<T> OnDisabled;

        public Entity WatchedEntity { get; private set; }

        public static PresentationEntityScope<T> Create(World world, Entity entity, in ObserverConfig config)
        {
#if DOTS_OBSERVER_MANUAL_FLUSH
            var sys = null as ObserverPresentationSystem;
#else
            var sys = ObserverPresentationSystem.GetOrCreate(world);
#endif
            if (sys == null)
                throw new System.ArgumentException("[DotsObserver] World is not created.", nameof(world));

            var scope = new PresentationEntityScope<T>();
            scope._system = sys;
            scope.WatchedEntity = entity;
            scope._observer = new EntityObserver<T>();
            scope._observer.OnCreate(sys, in config, entity);
            
#if !DOTS_OBSERVER_MANUAL_FLUSH
            sys?.Register(scope);
#endif
            return scope;
        }

        public static PresentationEntityScope<T> CreateWildcard(World world, in ObserverConfig config)
        {
            return Create(world, Entity.Null, in config);
        }

        public void Update(SystemBase system)
        {
            if (_disposed) throw new System.ObjectDisposedException(nameof(PresentationEntityScope<T>), "[DotsObserver] Scope already disposed.");
            _observer.Update(system);
        }

        public void Flush(SystemBase system, Allocator allocator = Allocator.Temp)
        {
            if (_disposed) throw new System.ObjectDisposedException(nameof(PresentationEntityScope<T>), "[DotsObserver] Scope already disposed.");
            system.CheckedStateRef.Dependency.Complete();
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
            if (_disposed) throw new System.ObjectDisposedException(nameof(PresentationEntityScope<T>), "[DotsObserver] Scope already disposed.");
            Update(system);
            Flush(system, allocator);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _system?.Unregister(this);
            _observer.Dispose();
        }
    }
}