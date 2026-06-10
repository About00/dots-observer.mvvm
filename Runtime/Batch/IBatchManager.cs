using Unity.Jobs;
using Unity.Entities;

namespace DotsObserver.MVVM
{
    internal interface IBatchManager
    {
        JobHandle ScheduleUpdate(SystemBase system, JobHandle inputDep);
        void Flush(SystemBase system);
        int Count { get; }
    }

    internal interface IBatchManager<T> : IBatchManager where T : unmanaged, IComponentData
    {
        void Add(PresentationEntityScope<T> scope);
        void Remove(PresentationEntityScope<T> scope);
    }
}