using System;
using System.Collections.Generic;
using Unity.Entities;

namespace DotsObserver.MVVM
{
    internal static class BatchRegistry
    {
        private static readonly Dictionary<Type, object> _componentBatches = new();
        private static readonly Dictionary<Type, object> _bufferBatches = new();

        public static IBatchManager<T> GetOrCreateComponentBatch<T>() where T : unmanaged, IComponentData
        {
            if (!_componentBatches.TryGetValue(typeof(T), out var b))
            {
                if (TypeTraits<T>.IsEnableable)
                {
                    var type = typeof(ObserverEnableableBatchManager<>).MakeGenericType(typeof(T));
                    b = (IBatchManager<T>)Activator.CreateInstance(type);
                }
                else
                {
                    b = new ObserverBatchManager<T>();
                }
                _componentBatches[typeof(T)] = b;
            }
            return (IBatchManager<T>)b;
        }

        public static ObserverBufferBatchManager<T> GetOrCreateBufferBatch<T>() where T : unmanaged, IBufferElementData
        {
            if (!_bufferBatches.TryGetValue(typeof(T), out var b))
            {
                b = new ObserverBufferBatchManager<T>();
                _bufferBatches[typeof(T)] = b;
            }
            return (ObserverBufferBatchManager<T>)b;
        }

        public static IEnumerable<IBatchManager> GetAllComponentBatches()
        {
            foreach (var kv in _componentBatches) yield return (IBatchManager)kv.Value;
        }

        public static IEnumerable<IBatchManager> GetAllBufferBatches()
        {
            foreach (var kv in _bufferBatches) yield return (IBatchManager)kv.Value;
        }
    }
}