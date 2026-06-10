using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace DotsObserver.MVVM
{
    public interface IPresentationEntityScope : System.IDisposable
    {
        bool IsEnabled { get; }
        void Enable();
        void Disable();
        void Update(SystemBase system);
        JobHandle ScheduleUpdate(SystemBase system, JobHandle inputDep);
        void Flush(SystemBase system, Allocator allocator = Allocator.Temp);
        void UpdateAndFlush(SystemBase system, Allocator allocator = Allocator.Temp);
    }
}