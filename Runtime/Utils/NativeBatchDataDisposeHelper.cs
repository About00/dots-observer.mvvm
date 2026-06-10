using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace DotsObserver.MVVM
{
    /// <summary>
    /// Асинхронный Dispose для NativeArray с вложенными NativeContainer.
    ///
    /// NativeArray&lt;T&gt;.Dispose(JobHandle) внутри создаёт NativeArrayDisposeJob с полем Data = NativeArray&lt;T&gt;.
    /// Когда T содержит NativeParallelHashMap / NativeQueue, safety-система отклоняет Schedule:
    ///   «Nested native containers are illegal in jobs».
    ///
    /// Решение полностью воспроизводит поведение стандартного Dispose(JobHandle):
    ///   1. AtomicSafetyHandle освобождается синхронно (атомарная операция, то же самое делает оригинал).
    ///   2. Backing memory освобождается асинхронно после dep через этот джоб (сырой указатель - без вложенных контейнеров).
    ///
    /// Вложенные контейнеры (State, CurrentSet, Events) НЕ затрагиваются:
    ///   они принадлежат Observer (Allocator.Persistent) и не входят в backing memory массива.
    /// </summary>
    [BurstCompile]
    internal unsafe struct FreeBatchDataArrayJob : IJob
    {
        [NativeDisableUnsafePtrRestriction]
        public void* Ptr;
        public Allocator Allocator;

        public void Execute()
        {
            if (Ptr != null)
                UnsafeUtility.Free(Ptr, Allocator);
        }
    }

    internal static class NativeBatchDataDisposeHelper
    {
        /// <summary>
        /// Полный аналог NativeArray&lt;T&gt;.Dispose(JobHandle) для массивов с вложенными NativeContainer.
        /// После вызова <paramref name="array"/> устанавливается в default (как и стандартный Dispose).
        /// </summary>
        public static unsafe JobHandle DisposeAsync<T>(ref NativeArray<T> array, JobHandle dep)
            where T : unmanaged
        {
            if (!array.IsCreated) return dep;

#if ENABLE_UNITY_COLLECTIONS_CHECKS
            // Стандартный Dispose(JobHandle) тоже освобождает handle синхронно — это нормально
            AtomicSafetyHandle.Release(NativeArrayUnsafeUtility.GetAtomicSafetyHandle(array));
#endif
            var job = new FreeBatchDataArrayJob
            {
                Ptr       = NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(array),
                Allocator = Allocator.TempJob
            };

            var handle = job.Schedule(dep);
            array = default; // backing memory передана джобу - ссылку обнуляем как и в стандартном Dispose
            return handle;
        }
    }
}