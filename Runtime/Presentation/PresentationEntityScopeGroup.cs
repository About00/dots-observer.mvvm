using System;
using UnityEngine;

namespace DotsObserver.MVVM
{
    public sealed class PresentationEntityScopeGroup : IDisposable
    {
        private IDisposable[] _scopes;
        private int _count;
        private bool _disposed;

        public PresentationEntityScopeGroup(int initialCapacity = 4)
        {
            _scopes = new IDisposable[Math.Max(initialCapacity, 1)];
            _count = 0;
        }

        public int Count => _count;

        public void Add(IDisposable scope)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(PresentationEntityScopeGroup), "[DotsObserver] Group already disposed.");
            if (scope == null) throw new ArgumentNullException(nameof(scope));

            EnsureCapacity();
            _scopes[_count++] = scope;
        }
        
        public void EnableAll()
        {
            for (int i = 0; i < _count; i++)
            {
                if (_scopes[i] is IPresentationEntityScope scope)
                    scope.Enable();
            }
        }

        public void DisableAll()
        {
            for (int i = 0; i < _count; i++)
            {
                if (_scopes[i] is IPresentationEntityScope scope)
                    scope.Disable();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            for (int i = 0; i < _count; i++)
            {
                try
                {
                    _scopes[i]?.Dispose();
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[DotsObserver] PresentationEntityScopeGroup.Dispose() exception at index {i}: {ex}");
                }
                _scopes[i] = null;
            }
            _count = 0;
        }

        private void EnsureCapacity()
        {
            if (_count < _scopes.Length) return;
            var newArr = new IDisposable[_scopes.Length * 2];
            Array.Copy(_scopes, newArr, _count);
            _scopes = newArr;
        }
    }
}