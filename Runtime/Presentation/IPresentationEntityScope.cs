using Unity.Collections;
using Unity.Entities;

namespace DotsObserver.MVVM
{
    public interface IPresentationEntityScope : System.IDisposable
    {
        void Update(SystemBase system);
        void Flush(SystemBase system, Allocator allocator = Allocator.Temp);
        void UpdateAndFlush(SystemBase system, Allocator allocator = Allocator.Temp);
    }
}