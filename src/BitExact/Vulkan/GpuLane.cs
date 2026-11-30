using static BitExact.Vulkan.Vk;

namespace BitExact.Vulkan;

public sealed unsafe partial class GpuDevice
{
    internal readonly List<GpuLane> _openLanes = new();

    /// <summary>
    /// A queue of this device with its own command buffers, fences, timestamp
    /// queries and timeline semaphore. <paramref name="name"/> is one of
    /// <see cref="LaneNames"/>; the device must have been opened with
    /// <see cref="DeviceOptions.Lanes"/> for anything but "main". Opening
    /// "main" shares the queue that <see cref="RunSequence"/> uses: do not use
    /// both at the same time.
    /// </summary>
    public GpuLane Lane(string name, int slots = 4)
    {
        int i = _lanes.FindIndex(l => l.Name == name);
        if (i < 0) throw new ArgumentException($"no queue '{name}' (opened: {string.Join(", ", LaneNames)})");
        var (n, family, index, flags, bits) = _lanes[i];
        nint q;
        vkGetDeviceQueue(_device, family, index, &q);
        var lane = new GpuLane(this, n, family, q, flags, bits, slots);
        _openLanes.Add(lane);
        return lane;
    }
}

/// <summary>
/// One queue for transfer and overlap experiments. Usage per submission:
/// <see cref="Begin"/>(slot), record copies, dispatches, barriers and
/// timestamps, <see cref="End"/>, <see cref="Submit"/>. Each slot has its own
/// command buffer, fence, descriptor pool and range of timestamp queries, so
/// several submissions can be in flight.
/// </summary>
public sealed unsafe class GpuLane : IDisposable
{
    readonly GpuDevice _d;
    readonly nint _dev, _queue;
    readonly ulong _pool;
    readonly ulong[] _query;          // one pool per slot (validation tracks pools, not ranges)
    readonly nint[] _cmd;
    readonly ulong[] _fence, _desc;
    readonly bool[] _pending;
    readonly uint[] _used;
    const uint QueriesPerSlot = 256, SetsPerSlot = 256;
    int _slot = -1;

    public string Name { get; }
    public uint Family { get; }
    public bool CanCompute { get; }
    public uint TimestampBits { get; }
    /// <summary>Timeline semaphore signalled by <see cref="Submit"/>.</summary>
    public ulong Timeline { get; }
    /// <summary>Last value <see cref="Submit"/> signalled on <see cref="Timeline"/>.</summary>
    public ulong TimelineValue { get; private set; }

    internal GpuLane(GpuDevice d, string name, uint family, nint queue, uint flags, uint tsBits, int slots)
    {
        _d = d; _dev = d._device; _queue = queue;
        Name = name; Family = family; CanCompute = (flags & QUEUE_COMPUTE_BIT) != 0; TimestampBits = tsBits;
        var cpci = new VkCommandPoolCreateInfo { sType = ST_COMMAND_POOL_CREATE_INFO, flags = CMD_POOL_RESET_COMMAND_BUFFER, queueFamilyIndex = family };
        ulong pool;
        Check(vkCreateCommandPool(_dev, &cpci, 0, &pool), "vkCreateCommandPool");
        _pool = pool;
        _query = new ulong[slots];
        _cmd = new nint[slots]; _fence = new ulong[slots]; _desc = new ulong[slots]; _pending = new bool[slots]; _used = new uint[slots];
        var cbai = new VkCommandBufferAllocateInfo { sType = ST_COMMAND_BUFFER_ALLOCATE_INFO, commandPool = _pool, commandBufferCount = (uint)slots };
        fixed (nint* c = _cmd) Check(vkAllocateCommandBuffers(_dev, &cbai, c), "vkAllocateCommandBuffers");
        for (int s = 0; s < slots; s++)
        {
            var fci = new VkFenceCreateInfo { sType = ST_FENCE_CREATE_INFO };
            ulong f;
            Check(vkCreateFence(_dev, &fci, 0, &f), "vkCreateFence");
            _fence[s] = f;
            if (CanCompute)
            {
                var ps = new VkDescriptorPoolSize { type = DESCRIPTOR_TYPE_STORAGE_BUFFER, descriptorCount = GpuDevice.Bindings * SetsPerSlot };
                var dpci = new VkDescriptorPoolCreateInfo { sType = ST_DESCRIPTOR_POOL_CREATE_INFO, maxSets = SetsPerSlot, poolSizeCount = 1, pPoolSizes = (nint)(&ps) };
                ulong dp;
                Check(vkCreateDescriptorPool(_dev, &dpci, 0, &dp), "vkCreateDescriptorPool");
                _desc[s] = dp;
            }
        }
        if (tsBits > 0)
            for (int s = 0; s < slots; s++)
            {
                var qpci = new VkQueryPoolCreateInfo { sType = ST_QUERY_POOL_CREATE_INFO, queryType = QUERY_TYPE_TIMESTAMP, queryCount = QueriesPerSlot };
                ulong qp;
                Check(vkCreateQueryPool(_dev, &qpci, 0, &qp), "vkCreateQueryPool");
                _query[s] = qp;
            }
        var tci = new VkSemaphoreTypeCreateInfo { sType = ST_SEMAPHORE_TYPE_CREATE_INFO, semaphoreType = SEMAPHORE_TYPE_TIMELINE, initialValue = 0 };
        var sci = new VkSemaphoreCreateInfo { sType = ST_SEMAPHORE_CREATE_INFO, pNext = (nint)(&tci) };
        ulong sem;
        Check(vkCreateSemaphore(_dev, &sci, 0, &sem), "vkCreateSemaphore");
        Timeline = sem;
    }

    public int Slots => _cmd.Length;

    /// <summary>Waits for the slot's previous submission, then starts recording into it.</summary>
    public void Begin(int slot = 0)
    {
        Wait(slot);
        _slot = slot;
        nint cmd = _cmd[slot];
        Check(vkResetCommandBuffer(cmd, 0), "vkResetCommandBuffer");
        if (_query[slot] != 0) vkResetQueryPool(_dev, _query[slot], 0, QueriesPerSlot);
        if (_desc[slot] != 0) Check(vkResetDescriptorPool(_dev, _desc[slot], 0), "vkResetDescriptorPool");
        _used[slot] = 0;
        var begin = new VkCommandBufferBeginInfo { sType = ST_COMMAND_BUFFER_BEGIN_INFO, flags = CMD_BUFFER_USAGE_ONE_TIME_SUBMIT };
        Check(vkBeginCommandBuffer(cmd, &begin), "vkBeginCommandBuffer");
    }

    nint Cmd => _slot >= 0 ? _cmd[_slot] : throw new InvalidOperationException("Begin first");

    /// <summary>Writes a timestamp (top of pipe if <paramref name="top"/>, else after all earlier commands); returns its index in the slot, -1 without timestamps.</summary>
    public int Stamp(bool top = false)
    {
        if (_query[_slot] == 0) return -1;
        uint q = _used[_slot]++;
        if (q >= QueriesPerSlot) throw new InvalidOperationException("too many timestamps");
        vkCmdWriteTimestamp(Cmd, top ? STAGE_TOP_OF_PIPE : STAGE_BOTTOM_OF_PIPE, _query[_slot], q);
        return (int)q;
    }

    public void Copy(GpuBuffer src, GpuBuffer dst, ulong size, ulong srcOffset = 0, ulong dstOffset = 0)
    {
        var region = new VkBufferCopy { srcOffset = srcOffset, dstOffset = dstOffset, size = size };
        vkCmdCopyBuffer(Cmd, src.Handle, dst.Handle, 1, &region);
    }

    /// <summary>A full memory dependency between everything before and after (including host reads after the submission).</summary>
    public void Barrier()
    {
        uint shader = CanCompute ? ACCESS_SHADER_READ | ACCESS_SHADER_WRITE | ACCESS_INDIRECT_COMMAND_READ : 0;
        var b = new VkMemoryBarrier
        {
            sType = ST_MEMORY_BARRIER,
            srcAccessMask = (shader & ACCESS_SHADER_WRITE) | ACCESS_TRANSFER_WRITE,
            dstAccessMask = shader | ACCESS_TRANSFER_READ | ACCESS_TRANSFER_WRITE | ACCESS_HOST_READ,
        };
        vkCmdPipelineBarrier(Cmd, STAGE_ALL_COMMANDS, STAGE_ALL_COMMANDS | STAGE_HOST, 0, 1, &b, 0, 0, 0, 0);
    }

    public void Dispatch(GpuDevice.Step st)
    {
        if (!CanCompute) throw new InvalidOperationException($"queue {Name} has no compute");
        ulong layout = _d._setLayout;
        var ai = new VkDescriptorSetAllocateInfo { sType = ST_DESCRIPTOR_SET_ALLOCATE_INFO, descriptorPool = _desc[_slot], descriptorSetCount = 1, pSetLayouts = (nint)(&layout) };
        ulong set;
        Check(vkAllocateDescriptorSets(_dev, &ai, &set), "vkAllocateDescriptorSets");
        _d.WriteSet(set, st.Buffers);
        nint cmd = Cmd;
        vkCmdBindPipeline(cmd, PIPELINE_BIND_POINT_COMPUTE, st.Pipeline);
        vkCmdBindDescriptorSets(cmd, PIPELINE_BIND_POINT_COMPUTE, _d._pipeLayout, 0, 1, &set, 0, null);
        var pc = st.Params;
        vkCmdPushConstants(cmd, _d._pipeLayout, SHADER_STAGE_COMPUTE, 0, 16, &pc);
        if (st.Indirect is null) vkCmdDispatch(cmd, st.Groups, 1, 1);
        else vkCmdDispatchIndirect(cmd, st.Indirect.Handle, 0);
    }

    /// <summary>Dispatches the steps with a barrier between consecutive ones (as <see cref="GpuDevice.RunSequence"/>).</summary>
    public void Steps(IReadOnlyList<GpuDevice.Step> steps)
    {
        for (int i = 0; i < steps.Count; i++)
        {
            if (i > 0) Barrier();
            Dispatch(steps[i]);
        }
    }

    public void End()
    {
        Check(vkEndCommandBuffer(Cmd), "vkEndCommandBuffer");
    }

    /// <summary>
    /// Submits the recorded slot. Waits on the GPU for each (lane, value) in
    /// <paramref name="waits"/> (their timeline semaphores); signals this lane's
    /// timeline with the next value if <paramref name="signal"/>, and the slot's
    /// fence. Returns the signalled value (0 if none).
    /// </summary>
    public ulong Submit(IReadOnlyList<(GpuLane Lane, ulong Value)>? waits = null, bool signal = true)
    {
        int slot = _slot;
        _slot = -1;
        int nw = waits?.Count ?? 0;
        ulong* wsem = stackalloc ulong[Math.Max(nw, 1)];
        ulong* wval = stackalloc ulong[Math.Max(nw, 1)];
        uint* wstage = stackalloc uint[Math.Max(nw, 1)];
        for (int i = 0; i < nw; i++) { wsem[i] = waits![i].Lane.Timeline; wval[i] = waits[i].Value; wstage[i] = STAGE_ALL_COMMANDS; }
        ulong sigSem = Timeline, sigVal = signal ? TimelineValue + 1 : 0;
        var tsi = new VkTimelineSemaphoreSubmitInfo
        {
            sType = ST_TIMELINE_SEMAPHORE_SUBMIT_INFO,
            waitSemaphoreValueCount = (uint)nw, pWaitSemaphoreValues = (nint)wval,
            signalSemaphoreValueCount = signal ? 1u : 0u, pSignalSemaphoreValues = (nint)(&sigVal),
        };
        nint cmd = _cmd[slot];
        var si = new VkSubmitInfo
        {
            sType = ST_SUBMIT_INFO, pNext = (nint)(&tsi),
            waitSemaphoreCount = (uint)nw, pWaitSemaphores = (nint)wsem, pWaitDstStageMask = (nint)wstage,
            commandBufferCount = 1, pCommandBuffers = (nint)(&cmd),
            signalSemaphoreCount = signal ? 1u : 0u, pSignalSemaphores = (nint)(&sigSem),
        };
        ulong f = _fence[slot];
        Check(vkResetFences(_dev, 1, &f), "vkResetFences");
        Check(vkQueueSubmit(_queue, 1, &si, f), "vkQueueSubmit");
        _pending[slot] = true;
        if (signal) TimelineValue = sigVal;
        return signal ? sigVal : 0;
    }

    /// <summary>Waits on the host for the slot's fence (no-op if nothing is pending).</summary>
    public void Wait(int slot = 0)
    {
        if (!_pending[slot]) return;
        ulong f = _fence[slot];
        Check(vkWaitForFences(_dev, 1, &f, 1, ulong.MaxValue), "vkWaitForFences");
        _pending[slot] = false;
    }

    /// <summary>True if the slot has no submission in flight (checks its fence without waiting).</summary>
    public bool Done(int slot)
    {
        if (!_pending[slot]) return true;
        if (vkGetFenceStatus(_dev, _fence[slot]) != 0) return false;
        _pending[slot] = false;
        return true;
    }

    /// <summary>Waits on the host until this lane's timeline reaches <paramref name="value"/>.</summary>
    public void WaitTimeline(ulong value)
    {
        ulong sem = Timeline;
        var wi = new VkSemaphoreWaitInfo { sType = ST_SEMAPHORE_WAIT_INFO, semaphoreCount = 1, pSemaphores = (nint)(&sem), pValues = (nint)(&value) };
        Check(vkWaitSemaphores(_dev, &wi, ulong.MaxValue), "vkWaitSemaphores");
    }

    /// <summary>Submits nothing and waits until the queue is idle.</summary>
    public void Idle() => Check(vkQueueWaitIdle(_queue), "vkQueueWaitIdle");

    /// <summary>The first <paramref name="count"/> timestamps of a finished slot, in microseconds of device time.</summary>
    public double[] Stamps(int slot, int count)
    {
        if (_query[slot] == 0 || count == 0) return [];
        var raw = new ulong[count];
        fixed (ulong* p = raw)
            Check(vkGetQueryPoolResults(_dev, _query[slot], 0, (uint)count, (nuint)(count * 8), p, 8, QUERY_RESULT_64 | QUERY_RESULT_WAIT), "vkGetQueryPoolResults");
        ulong mask = TimestampBits >= 64 ? ulong.MaxValue : (1UL << (int)TimestampBits) - 1;
        double per = _d.Info.TimestampPeriodNs / 1000.0;
        return raw.Select(r => (r & mask) * per).ToArray();
    }

    public void Dispose()
    {
        if (!_d._openLanes.Remove(this)) return;
        Idle();
        foreach (var f in _fence) vkDestroyFence(_dev, f, 0);
        foreach (var dp in _desc) if (dp != 0) vkDestroyDescriptorPool(_dev, dp, 0);
        foreach (var qp in _query) if (qp != 0) vkDestroyQueryPool(_dev, qp, 0);
        vkDestroySemaphore(_dev, Timeline, 0);
        vkDestroyCommandPool(_dev, _pool, 0);
    }
}
