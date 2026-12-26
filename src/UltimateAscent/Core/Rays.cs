using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace UltimateAscent.Core;

/// <summary>Many looks at once, spread over the processors.</summary>
internal sealed class Rays
{
    private readonly QueryParameters what;
    private NativeArray<RaycastCommand> looks;
    private NativeArray<RaycastHit> answers;
    private JobHandle job;
    private bool going;
    private int count;

    internal Rays(int layers)
    {
        what = new QueryParameters(layers, false, QueryTriggerInteraction.Ignore, false);
    }

    internal RaycastHit this[int i] => answers[i];

    internal static bool Met(RaycastHit hit) => hit.normal != Vector3.zero;

    internal void Clear()
    {
        Wait();
        count = 0;
    }

    internal void Add(Vector3 from, Vector3 way, float length)
    {
        if (!looks.IsCreated || count == looks.Length)
        {
            NativeArray<RaycastCommand> more = new NativeArray<RaycastCommand>(Mathf.Max(256, count * 2), Allocator.Persistent);
            if (looks.IsCreated)
            {
                NativeArray<RaycastCommand>.Copy(looks, more, count);
                looks.Dispose();
                answers.Dispose();
            }
            looks = more;
            answers = new NativeArray<RaycastHit>(more.Length, Allocator.Persistent);
        }
        looks[count++] = new RaycastCommand(from, way, what, length);
    }

    internal void Go()
    {
        job = RaycastCommand.ScheduleBatch(looks.GetSubArray(0, count), answers.GetSubArray(0, count), 16);
        JobHandle.ScheduleBatchedJobs();
        going = true;
    }

    internal void Wait()
    {
        if (going)
        {
            job.Complete();
            going = false;
        }
    }
}
