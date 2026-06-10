using System;
using System.Collections.Generic;
using Unity.Entities;

namespace DotsObserver.MVVM
{
    public sealed class PresentationEntityScopeBuilder : IDisposable
    {
        private readonly World _world;
        private readonly ObserverConfig _config;
        private readonly List<IDisposable> _scopes = new();

        public PresentationEntityScopeBuilder(World world, in ObserverConfig config)
        {
            if (world == null || !world.IsCreated)
                throw new ArgumentException("[DotsObserver] World is null or not created.", nameof(world));
            _world = world;
            _config = config;
        }

        public PresentationEntityScopeBuilder(World world) : this(world, ObserverConfig.Default) { }

        public PresentationEntityScope<T> Watch<T>(Entity entity,
            ComponentChangedHandler<T> onChange = null,
            ComponentCreatedHandler<T> onCreated = null,
            ComponentDestroyedHandler<T> onDestroyed = null,
            ComponentEnabledHandler<T> onEnabled = null,
            ComponentDisabledHandler<T> onDisabled = null)
            where T : unmanaged, IComponentData
        {
            var scope = PresentationEntityScope<T>.Create(_world, entity, _config);
            if (onCreated != null) scope.OnCreated += onCreated;
            if (onChange != null) scope.OnChanged += onChange;
            if (onDestroyed != null) scope.OnDestroyed += onDestroyed;
            if (onEnabled != null) scope.OnEnabled += onEnabled;
            if (onDisabled != null) scope.OnDisabled += onDisabled;
            _scopes.Add(scope);
            return scope;
        }
        
        public PresentationEntityScope<T> Watch<T>(
            EntityQuery customQuery,
            ComponentChangedHandler<T>   onChange    = null,
            ComponentCreatedHandler<T>   onCreated   = null,
            ComponentDestroyedHandler<T> onDestroyed = null,
            ComponentEnabledHandler<T>   onEnabled   = null,
            ComponentDisabledHandler<T>  onDisabled  = null,
            Entity watchedEntity = default)
            where T : unmanaged, IComponentData
        {
            var scope = PresentationEntityScope<T>.Create(_world, customQuery, _config, watchedEntity);
            if (onCreated   != null) scope.OnCreated   += onCreated;
            if (onChange    != null) scope.OnChanged   += onChange;
            if (onDestroyed != null) scope.OnDestroyed += onDestroyed;
            if (onEnabled   != null) scope.OnEnabled   += onEnabled;
            if (onDisabled  != null) scope.OnDisabled  += onDisabled;
            _scopes.Add(scope);
            return scope;
        }

        public PresentationEntityScope<T> WatchAll<T>(
            ComponentChangedHandler<T> onChange = null,
            ComponentCreatedHandler<T> onCreated = null,
            ComponentDestroyedHandler<T> onDestroyed = null)
            where T : unmanaged, IComponentData
        {
            var scope = PresentationEntityScope<T>.CreateWildcard(_world, _config);
            if (onCreated != null) scope.OnCreated += onCreated;
            if (onChange != null) scope.OnChanged += onChange;
            if (onDestroyed != null) scope.OnDestroyed += onDestroyed;
            _scopes.Add(scope);
            return scope;
        }

        public PresentationBufferScope<T> WatchBuffer<T>(Entity entity,
            BufferChangedHandler<T> onChanged = null,
            BufferCreatedHandler<T> onCreated = null,
            BufferDestroyedHandler<T> onDestroyed = null)
            where T : unmanaged, IBufferElementData
        {
            var scope = PresentationBufferScope<T>.Create(_world, entity, _config);
            if (onCreated != null) scope.OnBufferCreated += onCreated;
            if (onChanged != null) scope.OnBufferChanged += onChanged;
            if (onDestroyed != null) scope.OnBufferDestroyed += onDestroyed;
            _scopes.Add(scope);
            return scope;
        }

        public PresentationEntityScopeGroup Build()
        {
            var group = new PresentationEntityScopeGroup(_scopes.Count);
            foreach (var s in _scopes) group.Add(s);
            _scopes.Clear();
            return group;
        }

        public void Dispose()
        {
            foreach (var s in _scopes)
            {
                try { s.Dispose(); }
                catch (Exception ex) { UnityEngine.Debug.LogError($"[DotsObserver] Builder dispose: {ex}"); }
            }
            _scopes.Clear();
        }
    }
}