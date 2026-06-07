using Unity.Collections;
using Unity.Entities;

namespace DotsObserver.MVVM
{
    public sealed class PresentationBufferScope<T> : IPresentationEntityScope where T : unmanaged, IBufferElementData
    {
        private BufferObserver<T> _observer;
        private bool _disposed;
        private ObserverPresentationSystem _system;

        public event BufferCreatedHandler<T> OnBufferCreated;
        public event BufferChangedHandler<T> OnBufferChanged;
        public event BufferDestroyedHandler<T> OnBufferDestroyed;

        public Entity WatchedEntity { get; private set; }

        public static PresentationBufferScope<T> Create(World world, Entity entity, in ObserverConfig config)
        {
#if DOTS_OBSERVER_MANUAL_FLUSH
            var sys = null as ObserverPresentationSystem;
#else
            var sys = ObserverPresentationSystem.GetOrCreate(world);
#endif
            if (sys == null)
                throw new System.ArgumentException("[DotsObserver] World is not created.", nameof(world));

            var scope = new PresentationBufferScope<T>();
            scope._system = sys;
            scope.WatchedEntity = entity;
            scope._observer = new BufferObserver<T>();
            scope._observer.OnCreate(sys, in config, entity);
            
#if !DOTS_OBSERVER_MANUAL_FLUSH
            sys?.Register(scope);
#endif
            return scope;
        }

        public static PresentationBufferScope<T> CreateWildcard(World world, in ObserverConfig config)
        {
            return Create(world, Entity.Null, in config);
        }

        public void Update(SystemBase system)
        {
            if (_disposed) throw new System.ObjectDisposedException(nameof(PresentationBufferScope<T>), "[DotsObserver] Scope already disposed.");
            _observer.Update(system);
        }

        public void Flush(SystemBase system, Allocator allocator = Allocator.Temp)
        {
            if (_disposed) throw new System.ObjectDisposedException(nameof(PresentationBufferScope<T>), "[DotsObserver] Scope already disposed.");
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
            if (_disposed) throw new System.ObjectDisposedException(nameof(PresentationBufferScope<T>), "[DotsObserver] Scope already disposed.");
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