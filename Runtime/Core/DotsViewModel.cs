using System;
using System.Collections.Generic;
using Unity.Entities;

namespace DotsObserver.MVVM
{
    public abstract class DotsViewModel : ViewModel, IDisposable
    {
        private const int DefaultCapacity = 8;
        private readonly List<IDisposable> _scopes;
        private bool _disposed;

        protected World World { get; private set; }

        protected DotsViewModel(int initialCapacity = DefaultCapacity)
        {
            _scopes = new List<IDisposable>(initialCapacity);
        }

        public void Initialize(World world)
        {
            if (World != null)
                throw new InvalidOperationException("[DotsObserver] DotsViewModel already initialized.");
            if (world == null || !world.IsCreated)
                throw new ArgumentNullException(nameof(world), "[DotsObserver] World is null or not created.");

            World = world;
            OnInitialize();
        }

        protected abstract void OnInitialize();

        protected PresentationEntityScope<T> Watch<T>(Entity entity) where T : unmanaged, IComponentData
        {
            ThrowIfDisposed();
            var scope = PresentationEntityScope<T>.Create(World, entity, ObserverConfig.Default);
            _scopes.Add(scope);
            return scope;
        }

        protected ComponentProperty<T> CreateProperty<T>(Entity entity, string propertyName) where T : unmanaged, IComponentData
        {
            ThrowIfDisposed();
            var prop = new ComponentProperty<T>(this, entity, propertyName, World);
            _scopes.Add(prop);
            return prop;
        }

        protected IDisposable BindProperty<T, TProp>(
            Entity entity,
            Func<TProp> getter,
            Action<TProp> setter,
            string propertyName,
            Func<T, TProp> selector,
            IEqualityComparer<TProp> comparer = null)
            where T : unmanaged, IComponentData
        {
            ThrowIfDisposed();
            var binding = DotsBinding.Bind<T, TProp>(
                entity, World, getter, setter, propertyName,
                selector, NotifyPropertyChanged, comparer);
            _scopes.Add(binding);
            return binding;
        }
        
        internal void RaisePropertyChanged(string propertyName) =>
            NotifyPropertyChanged(propertyName);

        public virtual void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            for (int i = 0; i < _scopes.Count; i++)
            {
                try { _scopes[i].Dispose(); }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogError($"[DotsObserver] DotsViewModel dispose: {ex}");
                }
            }
            _scopes.Clear();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(GetType().Name, "[DotsObserver] DotsViewModel disposed.");
        }
    }
}