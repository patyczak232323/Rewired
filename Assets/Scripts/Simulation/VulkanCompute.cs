#if !UNITY_5_3_OR_NEWER || UNITY_EDITOR || UNITY_STANDALONE
#define REWIRED_VULKAN
#endif

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DLS.Simulation
{
	// The small part of Vulkan that GpuSimulator needs: run one compute program on a graphics
	// card. Every graphics driver for NVIDIA, AMD and Intel on Windows and Linux includes
	// Vulkan, so players have nothing to install. The library is loaded by hand because it may
	// still be missing; then there are no devices, and Problem says why. Not used on Android
	// and WebGL.
	internal static class VulkanCompute
	{
		public sealed class Device
		{
			public string Name;
			internal IntPtr Handle;
			internal uint Type;
			public int MaxWorkGroupSize;
			public int SharedMemory; // bytes per work group
		}

		static readonly object sync = new();
		static Device[] devices;
		static volatile string problem = string.Empty;

		// Why there are no devices, in a few words.
		public static string Problem => problem;

		// All graphics cards, the best first. The first call loads the drivers and can take a moment.
		public static Device[] Devices
		{
			get
			{
				lock (sync)
				{
					if (devices != null) return devices;
					try
					{
						devices = FindDevices();
						if (devices.Length == 0 && problem.Length == 0) problem = "no graphics card with Vulkan";
					}
					catch (Exception e)
					{
						devices = Array.Empty<Device>();
						problem = e.Message;
					}

					return devices;
				}
			}
		}

#if REWIRED_VULKAN
		// ---- Vulkan's structures (vulkan_core.h) ----
		[StructLayout(LayoutKind.Sequential)] struct ApplicationInfo { public int Type; public IntPtr Next; public IntPtr Name; public uint Version; public IntPtr Engine; public uint EngineVersion; public uint ApiVersion; }
		[StructLayout(LayoutKind.Sequential)] struct InstanceInfo { public int Type; public IntPtr Next; public uint Flags; public IntPtr Application; public uint LayerCount; public IntPtr Layers; public uint ExtensionCount; public IntPtr Extensions; }
		[StructLayout(LayoutKind.Sequential)] struct QueueInfo { public int Type; public IntPtr Next; public uint Flags; public uint Family; public uint Count; public IntPtr Priorities; }
		[StructLayout(LayoutKind.Sequential)] struct DeviceInfo { public int Type; public IntPtr Next; public uint Flags; public uint QueueCount; public IntPtr Queues; public uint LayerCount; public IntPtr Layers; public uint ExtensionCount; public IntPtr Extensions; public IntPtr Features; }
		[StructLayout(LayoutKind.Sequential)] struct BufferInfo { public int Type; public IntPtr Next; public uint Flags; public ulong Size; public uint Usage; public uint Sharing; public uint FamilyCount; public IntPtr Families; }
		[StructLayout(LayoutKind.Sequential)] struct MemoryRequirements { public ulong Size; public ulong Alignment; public uint TypeBits; }
		[StructLayout(LayoutKind.Sequential)] struct MemoryInfo { public int Type; public IntPtr Next; public ulong Size; public uint MemoryType; }
		[StructLayout(LayoutKind.Sequential)] struct ShaderInfo { public int Type; public IntPtr Next; public uint Flags; public UIntPtr Size; public IntPtr Code; }
		[StructLayout(LayoutKind.Sequential)] struct LayoutBinding { public uint Binding; public uint Type; public uint Count; public uint Stages; public IntPtr Samplers; }
		[StructLayout(LayoutKind.Sequential)] struct SetLayoutInfo { public int Type; public IntPtr Next; public uint Flags; public uint Count; public IntPtr Bindings; }
		[StructLayout(LayoutKind.Sequential)] struct PipelineLayoutInfo { public int Type; public IntPtr Next; public uint Flags; public uint SetCount; public IntPtr Sets; public uint PushCount; public IntPtr Push; }
		[StructLayout(LayoutKind.Sequential)] struct MapEntry { public uint Constant; public uint Offset; public UIntPtr Size; }
		[StructLayout(LayoutKind.Sequential)] struct Specialization { public uint Count; public IntPtr Entries; public UIntPtr DataSize; public IntPtr Data; }
		[StructLayout(LayoutKind.Sequential)] struct StageInfo { public int Type; public IntPtr Next; public uint Flags; public uint Stage; public ulong Module; public IntPtr Name; public IntPtr Specialization; }
		[StructLayout(LayoutKind.Sequential)] struct PipelineInfo { public int Type; public IntPtr Next; public uint Flags; public StageInfo Stage; public ulong Layout; public ulong Base; public int BaseIndex; }
		[StructLayout(LayoutKind.Sequential)] struct PoolSize { public uint Type; public uint Count; }
		[StructLayout(LayoutKind.Sequential)] struct DescriptorPoolInfo { public int Type; public IntPtr Next; public uint Flags; public uint MaxSets; public uint SizeCount; public IntPtr Sizes; }
		[StructLayout(LayoutKind.Sequential)] struct SetInfo { public int Type; public IntPtr Next; public ulong Pool; public uint Count; public IntPtr Layouts; }
		[StructLayout(LayoutKind.Sequential)] struct DescriptorBuffer { public ulong Buffer; public ulong Offset; public ulong Range; }
		[StructLayout(LayoutKind.Sequential)] struct WriteSet { public int Type; public IntPtr Next; public ulong Set; public uint Binding; public uint Element; public uint Count; public uint DescriptorType; public IntPtr Images; public IntPtr Buffers; public IntPtr Views; }
		[StructLayout(LayoutKind.Sequential)] struct CommandPoolInfo { public int Type; public IntPtr Next; public uint Flags; public uint Family; }
		[StructLayout(LayoutKind.Sequential)] struct CommandInfo { public int Type; public IntPtr Next; public ulong Pool; public uint Level; public uint Count; }
		[StructLayout(LayoutKind.Sequential)] struct BeginInfo { public int Type; public IntPtr Next; public uint Flags; public IntPtr Inheritance; }
		[StructLayout(LayoutKind.Sequential)] struct Barrier { public int Type; public IntPtr Next; public uint Source; public uint Target; }
		[StructLayout(LayoutKind.Sequential)] struct CopyRegion { public ulong Source; public ulong Target; public ulong Size; }
		[StructLayout(LayoutKind.Sequential)] struct SubmitInfo { public int Type; public IntPtr Next; public uint WaitCount; public IntPtr Waits; public IntPtr WaitStages; public uint Count; public IntPtr Commands; public uint SignalCount; public IntPtr Signals; }
		[StructLayout(LayoutKind.Sequential)] struct FenceInfo { public int Type; public IntPtr Next; public uint Flags; }

		// ---- Its functions ----
		const CallingConvention Call = CallingConvention.StdCall;
		[UnmanagedFunctionPointer(Call)] delegate int CreateInstanceFn(ref InstanceInfo info, IntPtr allocator, out IntPtr instance);
		[UnmanagedFunctionPointer(Call)] delegate int EnumerateFn(IntPtr instance, ref uint count, [Out] IntPtr[] handles);
		[UnmanagedFunctionPointer(Call)] delegate void PropertiesFn(IntPtr physicalDevice, [Out] byte[] properties);
		[UnmanagedFunctionPointer(Call)] delegate void FamiliesFn(IntPtr physicalDevice, ref uint count, [Out] byte[] properties);
		[UnmanagedFunctionPointer(Call)] delegate int CreateDeviceFn(IntPtr physicalDevice, ref DeviceInfo info, IntPtr allocator, out IntPtr device);
		[UnmanagedFunctionPointer(Call)] delegate void GetQueueFn(IntPtr device, uint family, uint index, out IntPtr queue);
		// Every vkCreate... of a 64-bit handle, with the address of its info structure.
		[UnmanagedFunctionPointer(Call)] delegate int CreateFn(IntPtr device, IntPtr info, IntPtr allocator, out ulong handle);
		[UnmanagedFunctionPointer(Call)] delegate int CreatePipelineFn(IntPtr device, ulong cache, uint count, IntPtr info, IntPtr allocator, out ulong pipeline);
		[UnmanagedFunctionPointer(Call)] delegate int AllocateSetFn(IntPtr device, IntPtr info, out ulong handle);
		[UnmanagedFunctionPointer(Call)] delegate int AllocateCommandFn(IntPtr device, IntPtr info, out IntPtr command);
		[UnmanagedFunctionPointer(Call)] delegate void UpdateSetsFn(IntPtr device, uint count, IntPtr writes, uint copyCount, IntPtr copies);
		[UnmanagedFunctionPointer(Call)] delegate void RequirementsFn(IntPtr device, ulong buffer, out MemoryRequirements requirements);
		[UnmanagedFunctionPointer(Call)] delegate int BindMemoryFn(IntPtr device, ulong buffer, ulong memory, ulong offset);
		[UnmanagedFunctionPointer(Call)] delegate int MapMemoryFn(IntPtr device, ulong memory, ulong offset, ulong size, uint flags, out IntPtr address);
		[UnmanagedFunctionPointer(Call)] delegate int BeginFn(IntPtr command, IntPtr info);
		[UnmanagedFunctionPointer(Call)] delegate int HandleFn(IntPtr handle);
		[UnmanagedFunctionPointer(Call)] delegate void BindPipelineFn(IntPtr command, uint point, ulong pipeline);
		[UnmanagedFunctionPointer(Call)] delegate void BindSetsFn(IntPtr command, uint point, ulong layout, uint first, uint count, ref ulong sets, uint offsetCount, IntPtr offsets);
		[UnmanagedFunctionPointer(Call)] delegate void DispatchFn(IntPtr command, uint x, uint y, uint z);
		[UnmanagedFunctionPointer(Call)] delegate void DispatchIndirectFn(IntPtr command, ulong buffer, ulong offset);
		[UnmanagedFunctionPointer(Call)] delegate void BarrierFn(IntPtr command, uint sourceStages, uint targetStages, uint flags, uint count, ref Barrier barrier, uint bufferCount, IntPtr buffers, uint imageCount, IntPtr images);
		[UnmanagedFunctionPointer(Call)] delegate void CopyFn(IntPtr command, ulong source, ulong target, uint count, ref CopyRegion region);
		[UnmanagedFunctionPointer(Call)] delegate int SubmitFn(IntPtr queue, uint count, ref SubmitInfo info, ulong fence);
		[UnmanagedFunctionPointer(Call)] delegate int WaitFn(IntPtr device, uint count, ref ulong fences, uint all, ulong nanoseconds);
		[UnmanagedFunctionPointer(Call)] delegate int ResetFencesFn(IntPtr device, uint count, ref ulong fences);
		[UnmanagedFunctionPointer(Call)] delegate int FenceStatusFn(IntPtr device, ulong fence);
		[UnmanagedFunctionPointer(Call)] delegate void DestroyFn(IntPtr device, ulong handle, IntPtr allocator);
		[UnmanagedFunctionPointer(Call)] delegate void DestroyDeviceFn(IntPtr device, IntPtr allocator);

		static IntPtr library;
		static PropertiesFn getMemoryProperties;
		static FamiliesFn getFamilies;
		static CreateDeviceFn createDevice;
		static GetQueueFn getQueue;
		static CreateFn createBuffer, allocateMemory, createShader, createSetLayout, createPipelineLayout, createDescriptorPool, createCommandPool, createFence;
		static CreatePipelineFn createPipeline;
		static AllocateSetFn allocateSet;
		static AllocateCommandFn allocateCommand;
		static UpdateSetsFn updateSets;
		static RequirementsFn getRequirements;
		static BindMemoryFn bindMemory;
		static MapMemoryFn mapMemory;
		static BeginFn beginCommand;
		static HandleFn endCommand, waitIdle;
		static BindPipelineFn bindPipeline;
		static BindSetsFn bindSets;
		static DispatchFn dispatch;
		static DispatchIndirectFn dispatchIndirect;
		static BarrierFn pipelineBarrier;
		static CopyFn copyBuffer;
		static SubmitFn submit;
		static WaitFn waitForFence;
		static ResetFencesFn resetFence;
		static FenceStatusFn getFenceStatus;
		static DestroyFn destroyBuffer, freeMemory, destroyShader, destroySetLayout, destroyPipelineLayout, destroyPipeline, destroyDescriptorPool, destroyCommandPool, destroyFence;
		static DestroyDeviceFn destroyDevice;

		[DllImport("kernel32", EntryPoint = "LoadLibraryA", CharSet = CharSet.Ansi)] static extern IntPtr WindowsLoad(string name);
		[DllImport("kernel32", EntryPoint = "GetProcAddress", CharSet = CharSet.Ansi)] static extern IntPtr WindowsSymbol(IntPtr library, string name);
		[DllImport("libdl.so.2", EntryPoint = "dlopen")] static extern IntPtr LinuxLoad(string name, int flags);
		[DllImport("libdl.so.2", EntryPoint = "dlsym")] static extern IntPtr LinuxSymbol(IntPtr library, string name);

		static bool IsWindows => Environment.OSVersion.Platform == PlatformID.Win32NT;

		static T Get<T>(string name) where T : Delegate
		{
			IntPtr address = IsWindows ? WindowsSymbol(library, name) : LinuxSymbol(library, name);
			if (address == IntPtr.Zero) throw new EntryPointNotFoundException(name);
			return Marshal.GetDelegateForFunctionPointer<T>(address);
		}

		static void Check(int result, string what)
		{
			if (result != 0) throw new InvalidOperationException($"{what} failed (Vulkan error {result})");
		}

		static Device[] FindDevices()
		{
			try
			{
				library = IsWindows ? WindowsLoad("vulkan-1.dll") : LinuxLoad("libvulkan.so.1", 2);
			}
			catch (DllNotFoundException)
			{
				library = IntPtr.Zero;
			}

			if (library == IntPtr.Zero)
			{
				problem = "no Vulkan driver";
				return Array.Empty<Device>();
			}

			CreateInstanceFn createInstance = Get<CreateInstanceFn>("vkCreateInstance");
			EnumerateFn enumerate = Get<EnumerateFn>("vkEnumeratePhysicalDevices");
			PropertiesFn getProperties = Get<PropertiesFn>("vkGetPhysicalDeviceProperties");
			getMemoryProperties = Get<PropertiesFn>("vkGetPhysicalDeviceMemoryProperties");
			getFamilies = Get<FamiliesFn>("vkGetPhysicalDeviceQueueFamilyProperties");
			createDevice = Get<CreateDeviceFn>("vkCreateDevice");
			getQueue = Get<GetQueueFn>("vkGetDeviceQueue");
			createBuffer = Get<CreateFn>("vkCreateBuffer");
			allocateMemory = Get<CreateFn>("vkAllocateMemory");
			createShader = Get<CreateFn>("vkCreateShaderModule");
			createSetLayout = Get<CreateFn>("vkCreateDescriptorSetLayout");
			createPipelineLayout = Get<CreateFn>("vkCreatePipelineLayout");
			createDescriptorPool = Get<CreateFn>("vkCreateDescriptorPool");
			createCommandPool = Get<CreateFn>("vkCreateCommandPool");
			createFence = Get<CreateFn>("vkCreateFence");
			createPipeline = Get<CreatePipelineFn>("vkCreateComputePipelines");
			allocateSet = Get<AllocateSetFn>("vkAllocateDescriptorSets");
			allocateCommand = Get<AllocateCommandFn>("vkAllocateCommandBuffers");
			updateSets = Get<UpdateSetsFn>("vkUpdateDescriptorSets");
			getRequirements = Get<RequirementsFn>("vkGetBufferMemoryRequirements");
			bindMemory = Get<BindMemoryFn>("vkBindBufferMemory");
			mapMemory = Get<MapMemoryFn>("vkMapMemory");
			beginCommand = Get<BeginFn>("vkBeginCommandBuffer");
			endCommand = Get<HandleFn>("vkEndCommandBuffer");
			waitIdle = Get<HandleFn>("vkDeviceWaitIdle");
			bindPipeline = Get<BindPipelineFn>("vkCmdBindPipeline");
			bindSets = Get<BindSetsFn>("vkCmdBindDescriptorSets");
			dispatch = Get<DispatchFn>("vkCmdDispatch");
			dispatchIndirect = Get<DispatchIndirectFn>("vkCmdDispatchIndirect");
			pipelineBarrier = Get<BarrierFn>("vkCmdPipelineBarrier");
			copyBuffer = Get<CopyFn>("vkCmdCopyBuffer");
			submit = Get<SubmitFn>("vkQueueSubmit");
			waitForFence = Get<WaitFn>("vkWaitForFences");
			resetFence = Get<ResetFencesFn>("vkResetFences");
			getFenceStatus = Get<FenceStatusFn>("vkGetFenceStatus");
			destroyBuffer = Get<DestroyFn>("vkDestroyBuffer");
			freeMemory = Get<DestroyFn>("vkFreeMemory");
			destroyShader = Get<DestroyFn>("vkDestroyShaderModule");
			destroySetLayout = Get<DestroyFn>("vkDestroyDescriptorSetLayout");
			destroyPipelineLayout = Get<DestroyFn>("vkDestroyPipelineLayout");
			destroyPipeline = Get<DestroyFn>("vkDestroyPipeline");
			destroyDescriptorPool = Get<DestroyFn>("vkDestroyDescriptorPool");
			destroyCommandPool = Get<DestroyFn>("vkDestroyCommandPool");
			destroyFence = Get<DestroyFn>("vkDestroyFence");
			destroyDevice = Get<DestroyDeviceFn>("vkDestroyDevice");

			// The instance stays for as long as the program runs.
			IntPtr instance;
			using (Arena arena = new())
			{
				InstanceInfo info = new()
				{
					Type = 1,
					Application = arena.Add(new ApplicationInfo { Type = 0, Name = arena.Text("Rewired"), ApiVersion = 1u << 22 })
				};
				Check(createInstance(ref info, IntPtr.Zero, out instance), "vkCreateInstance");
			}

			uint count = 0;
			Check(enumerate(instance, ref count, null), "vkEnumeratePhysicalDevices");
			if (count == 0) return Array.Empty<Device>();
			IntPtr[] handles = new IntPtr[count];
			Check(enumerate(instance, ref count, handles), "vkEnumeratePhysicalDevices");

			// Vulkan can also run on the processor; that is only useful to test without a graphics card.
			bool anyDevice = Environment.GetEnvironmentVariable("REWIRED_GPU_ANY_DEVICE") == "1";
			const int processor = 4;

			List<Device> found = new();
			Dictionary<string, int> names = new();
			foreach (IntPtr handle in handles)
			{
				byte[] properties = new byte[4096]; // VkPhysicalDeviceProperties has 824
				getProperties(handle, properties);
				uint type = BitConverter.ToUInt32(properties, 16);
				if (type == processor && !anyDevice) continue;
				if (ComputeFamily(handle) < 0) continue;

				int end = Array.IndexOf(properties, (byte)0, 20);
				string name = Encoding.UTF8.GetString(properties, 20, end - 20).Trim();
				int bracket = name.IndexOf(" (", StringComparison.Ordinal); // Mesa adds the chip's code name
				if (bracket > 0) name = name.Substring(0, bracket);
				names.TryGetValue(name, out int before);
				names[name] = before + 1;
				if (before > 0) name += $" #{before + 1}";

				const int limits = 296;
				found.Add(new Device
				{
					Handle = handle,
					Name = name,
					Type = type,
					SharedMemory = (int)Math.Min(1 << 24, BitConverter.ToUInt32(properties, limits + 216)),
					// maxComputeWorkGroupInvocations and maxComputeWorkGroupSize[0]
					MaxWorkGroupSize = (int)Math.Min(1 << 16, Math.Min(BitConverter.ToUInt32(properties, limits + 232), BitConverter.ToUInt32(properties, limits + 236)))
				});
			}

			// A graphics card, then graphics built into the processor, then anything else.
			int Rank(Device device) => device.Type switch { 2 => 0, 1 => 1, processor => 3, _ => 2 };
			List<Device> ordered = new();
			for (int rank = 0; rank < 4; rank++) ordered.AddRange(found.FindAll(d => Rank(d) == rank));
			return ordered.ToArray();
		}

		// A family of queues that runs compute programs, if possible one that the graphics do not use.
		static int ComputeFamily(IntPtr physicalDevice)
		{
			const int size = 24;
			uint count = 0;
			getFamilies(physicalDevice, ref count, null);
			byte[] families = new byte[count * size];
			getFamilies(physicalDevice, ref count, families);

			int best = -1;
			for (int i = 0; i < count; i++)
			{
				uint flags = BitConverter.ToUInt32(families, i * size);
				if ((flags & 2) == 0) continue;
				if ((flags & 1) == 0) return i;
				if (best < 0) best = i;
			}

			return best;
		}

		// Unmanaged copies of structures, freed together.
		sealed class Arena : IDisposable
		{
			readonly List<IntPtr> blocks = new();

			IntPtr Allocate(int size)
			{
				IntPtr block = Marshal.AllocHGlobal(size);
				blocks.Add(block);
				return block;
			}

			public IntPtr Add<T>(params T[] values) where T : struct
			{
				int size = Marshal.SizeOf<T>();
				IntPtr block = Allocate(size * values.Length);
				for (int i = 0; i < values.Length; i++) Marshal.StructureToPtr(values[i], block + i * size, false);
				return block;
			}

			public IntPtr Bytes(byte[] values)
			{
				IntPtr block = Allocate(values.Length);
				Marshal.Copy(values, 0, block, values.Length);
				return block;
			}

			public IntPtr Text(string text) => Bytes(Encoding.UTF8.GetBytes(text + "\0"));

			public void Dispose()
			{
				foreach (IntPtr block in blocks) Marshal.FreeHGlobal(block);
				blocks.Clear();
			}
		}

		// One pass of a run: the program with its constant 1 set to Constant, in Groups work
		// groups, or as many as three words of buffer Indirect say from word Offset.
		public readonly struct Pass
		{
			public readonly int Constant;
			public readonly int Indirect;
			public readonly int Offset;
			public readonly int Groups;

			public Pass(int constant, int indirect = -1, int offset = 0, int groups = 1)
			{
				Constant = constant;
				Indirect = indirect;
				Offset = offset;
				Groups = groups;
			}
		}

		// One compute program on one device, with its buffers at bindings 0, 1, 2...
		public sealed class Session : IDisposable
		{
			const uint DeviceLocal = 1;
			const uint HostVisible = 2 | 4; // and coherent
			const uint HostCached = 8;
			const uint AllStages = 0x10000;
			const uint HostStage = 0x4000;
			const uint StorageBuffer = 7;

			IntPtr device;
			readonly IntPtr queue;
			readonly uint family;
			readonly byte[] memoryProperties = new byte[1024]; // VkPhysicalDeviceMemoryProperties has 520
			readonly List<(DestroyFn destroy, ulong handle)> cleanup = new();
			readonly ulong[] buffers;
			readonly IntPtr[] mapped; // where a buffer the processor can reach is; zero for the others
			readonly int stagingWords;
			readonly ulong staging;
			readonly IntPtr stagingMapped;
			readonly IntPtr[] runCommands;
			readonly IntPtr copyCommand;
			readonly IntPtr commandArray = Marshal.AllocHGlobal(IntPtr.Size);
			ulong fence;

			// runs: the runs that Run can start, each a row of passes.
			// contents: what each buffer starts with. shared: the buffers (by index) that the
			// processor reads or writes at every step.
			public Session(Device target, byte[] spirV, int workGroupSize, Pass[][] runs, Array[] contents, ICollection<int> shared)
			{
				using Arena arena = new();
				try
				{
					family = (uint)ComputeFamily(target.Handle);
					DeviceInfo deviceInfo = new()
					{
						Type = 3,
						QueueCount = 1,
						Queues = arena.Add(new QueueInfo { Type = 2, Family = family, Count = 1, Priorities = arena.Add(1f) })
					};
					Check(createDevice(target.Handle, ref deviceInfo, IntPtr.Zero, out device), "vkCreateDevice");
					getQueue(device, family, 0, out queue);
					getMemoryProperties(target.Handle, memoryProperties);

					fence = Create(createFence, arena.Add(new FenceInfo { Type = 8 }), destroyFence, "vkCreateFence");
					ulong pool = Create(createCommandPool, arena.Add(new CommandPoolInfo { Type = 39, Flags = 2, Family = family }), destroyCommandPool, "vkCreateCommandPool");
					IntPtr commandInfo = arena.Add(new CommandInfo { Type = 40, Pool = pool, Count = 1 });
					Check(allocateCommand(device, commandInfo, out copyCommand), "vkAllocateCommandBuffers");

					// ---- Buffers ----
					foreach (Array content in contents) stagingWords = Math.Max(stagingWords, content.Length);
					staging = CreateBuffer(stagingWords, true, out stagingMapped);
					buffers = new ulong[contents.Length];
					mapped = new IntPtr[contents.Length];
					for (int i = 0; i < contents.Length; i++)
					{
						buffers[i] = CreateBuffer(contents[i].Length, shared.Contains(i), out mapped[i]);
						Write(i, contents[i], 0, contents[i].Length);
					}

					// ---- Program ----
					LayoutBinding[] bindings = new LayoutBinding[buffers.Length];
					for (int i = 0; i < bindings.Length; i++) bindings[i] = new LayoutBinding { Binding = (uint)i, Type = StorageBuffer, Count = 1, Stages = 0x20 };
					ulong setLayout = Create(createSetLayout, arena.Add(new SetLayoutInfo { Type = 32, Count = (uint)bindings.Length, Bindings = arena.Add(bindings) }), destroySetLayout, "vkCreateDescriptorSetLayout");
					IntPtr setLayouts = arena.Add(setLayout);
					ulong layout = Create(createPipelineLayout, arena.Add(new PipelineLayoutInfo { Type = 30, SetCount = 1, Sets = setLayouts }), destroyPipelineLayout, "vkCreatePipelineLayout");
					ulong module = Create(createShader, arena.Add(new ShaderInfo { Type = 16, Size = new UIntPtr((uint)spirV.Length), Code = arena.Bytes(spirV) }), destroyShader, "vkCreateShaderModule");

					Dictionary<int, ulong> pipelines = new();
					IntPtr main = arena.Text("main");
					IntPtr constants = arena.Add(new MapEntry { Size = new UIntPtr(4) }, new MapEntry { Constant = 1, Offset = 4, Size = new UIntPtr(4) });
					foreach (Pass[] run in runs)
					{
						foreach (Pass pass in run)
						{
							if (pipelines.ContainsKey(pass.Constant)) continue;
							PipelineInfo pipelineInfo = new()
							{
								Type = 29,
								Layout = layout,
								BaseIndex = -1,
								Stage = new StageInfo
								{
									Type = 18,
									Stage = 0x20,
									Module = module,
									Name = main,
									// Constant 0 is the size of the work group.
									Specialization = arena.Add(new Specialization
									{
										Count = 2,
										Entries = constants,
										DataSize = new UIntPtr(8),
										Data = arena.Add(workGroupSize, pass.Constant)
									})
								}
							};
							Check(createPipeline(device, 0, 1, arena.Add(pipelineInfo), IntPtr.Zero, out ulong pipeline), "vkCreateComputePipelines");
							cleanup.Add((destroyPipeline, pipeline));
							pipelines.Add(pass.Constant, pipeline);
						}
					}

					// ---- Which buffer is which ----
					ulong descriptorPool = Create(createDescriptorPool, arena.Add(new DescriptorPoolInfo
					{
						Type = 33, MaxSets = 1, SizeCount = 1, Sizes = arena.Add(new PoolSize { Type = StorageBuffer, Count = (uint)buffers.Length })
					}), destroyDescriptorPool, "vkCreateDescriptorPool");
					Check(allocateSet(device, arena.Add(new SetInfo { Type = 34, Pool = descriptorPool, Count = 1, Layouts = setLayouts }), out ulong set), "vkAllocateDescriptorSets");
					WriteSet[] writes = new WriteSet[buffers.Length];
					for (int i = 0; i < writes.Length; i++)
					{
						writes[i] = new WriteSet
						{
							Type = 35, Set = set, Binding = (uint)i, Count = 1, DescriptorType = StorageBuffer,
							Buffers = arena.Add(new DescriptorBuffer { Buffer = buffers[i], Range = ulong.MaxValue })
						};
					}

					updateSets(device, (uint)writes.Length, arena.Add(writes), 0, IntPtr.Zero);

					// ---- Running it: recorded once, submitted many times ----
					runCommands = new IntPtr[runs.Length];
					for (int i = 0; i < runs.Length; i++)
					{
						Check(allocateCommand(device, commandInfo, out IntPtr command), "vkAllocateCommandBuffers");
						runCommands[i] = command;
						Begin(command, arena);
						bindSets(command, 1, layout, 0, 1, ref set, 0, IntPtr.Zero);
						for (int k = 0; k < runs[i].Length; k++)
						{
							Pass pass = runs[i][k];
							if (k > 0) Wait(command);
							bindPipeline(command, 1, pipelines[pass.Constant]);
							if (pass.Indirect < 0) dispatch(command, (uint)pass.Groups, 1, 1);
							else dispatchIndirect(command, buffers[pass.Indirect], (ulong)pass.Offset * 4);
						}

						End(command);
					}
				}
				catch
				{
					Dispose();
					throw;
				}
			}

			ulong Create(CreateFn create, IntPtr info, DestroyFn destroy, string name)
			{
				Check(create(device, info, IntPtr.Zero, out ulong handle), name);
				cleanup.Add((destroy, handle));
				return handle;
			}

			ulong CreateBuffer(int words, bool hostVisible, out IntPtr address)
			{
				using Arena arena = new();
				ulong size = (ulong)words * 4;
				const uint usage = 0x20 | 0x100 | 1 | 2; // storage, indirect, and copying from and to
				ulong buffer = Create(createBuffer, arena.Add(new BufferInfo { Type = 12, Size = size, Usage = usage }), destroyBuffer, "vkCreateBuffer");
				getRequirements(device, buffer, out MemoryRequirements requirements);
				int type = hostVisible
					? FindMemoryType(requirements.TypeBits, HostVisible | HostCached, HostVisible)
					: FindMemoryType(requirements.TypeBits, DeviceLocal, 0);
				ulong memory = Create(allocateMemory, arena.Add(new MemoryInfo { Type = 5, Size = requirements.Size, MemoryType = (uint)type }), freeMemory, "vkAllocateMemory");
				Check(bindMemory(device, buffer, memory, 0), "vkBindBufferMemory");
				address = IntPtr.Zero;
				if (hostVisible) Check(mapMemory(device, memory, 0, ulong.MaxValue, 0, out address), "vkMapMemory");
				return buffer;
			}

			int FindMemoryType(uint allowed, uint preferred, uint required)
			{
				int count = BitConverter.ToInt32(memoryProperties, 0);
				foreach (uint wanted in new[] { preferred, required })
				{
					for (int i = 0; i < count; i++)
					{
						if ((allowed & (1u << i)) == 0) continue;
						if ((BitConverter.ToUInt32(memoryProperties, 4 + i * 8) & wanted) == wanted) return i;
					}
				}

				throw new InvalidOperationException("no suitable graphics memory");
			}

			// Between the barriers of Begin and End everything written before is visible, and
			// everything written in between will be, to the device and the processor.
			void Begin(IntPtr command, Arena arena)
			{
				Check(beginCommand(command, arena.Add(new BeginInfo { Type = 42 })), "vkBeginCommandBuffer");
				Barrier barrier = new() { Type = 46, Source = 0x10000, Target = 0x8000 | 0x10000 }; // memory write -> read, write
				pipelineBarrier(command, AllStages | HostStage, AllStages, 0, 1, ref barrier, 0, IntPtr.Zero, 0, IntPtr.Zero);
			}

			// What comes after sees everything written before.
			void Wait(IntPtr command)
			{
				Barrier barrier = new() { Type = 46, Source = 0x10000, Target = 0x8000 | 0x10000 };
				pipelineBarrier(command, AllStages, AllStages, 0, 1, ref barrier, 0, IntPtr.Zero, 0, IntPtr.Zero);
			}

			void End(IntPtr command)
			{
				Barrier barrier = new() { Type = 46, Source = 0x10000, Target = 0x8000 | 0x2000 }; // memory write -> read, host read
				pipelineBarrier(command, AllStages, AllStages | HostStage, 0, 1, ref barrier, 0, IntPtr.Zero, 0, IntPtr.Zero);
				Check(endCommand(command), "vkEndCommandBuffer");
			}

			void Submit(IntPtr command)
			{
				Marshal.WriteIntPtr(commandArray, command);
				SubmitInfo info = new() { Type = 4, Count = 1, Commands = commandArray };
				Check(resetFence(device, 1, ref fence), "vkResetFences");
				Check(submit(queue, 1, ref info, fence), "vkQueueSubmit");

				// Most runs are over in well under a millisecond; sleeping would take longer.
				const int notReady = 1;
				for (int i = 0; i < 2000; i++)
				{
					int status = getFenceStatus(device, fence);
					if (status == 0) return;
					if (status != notReady) Check(status, "vkGetFenceStatus");
					Thread.SpinWait(20);
				}

				int result = waitForFence(device, 1, ref fence, 1, 60_000_000_000);
				if (result == 2) throw new TimeoutException("the graphics card did not answer");
				Check(result, "vkWaitForFences");
			}

			public void Run(int run) => Submit(runCommands[run]);

			public void Write(int buffer, Array data, int wordOffset, int count)
			{
				if (mapped[buffer] != IntPtr.Zero)
				{
					CopyToMemory(data, mapped[buffer] + wordOffset * 4, count);
					return;
				}

				CopyToMemory(data, stagingMapped, count);
				Copy(staging, buffers[buffer], 0, wordOffset, count);
			}

			public void Read(int buffer, uint[] data, int count)
			{
				IntPtr from = mapped[buffer];
				if (from == IntPtr.Zero)
				{
					Copy(buffers[buffer], staging, 0, 0, count);
					from = stagingMapped;
				}

				Marshal.Copy(from, (int[])(object)data, 0, count);
			}

			static void CopyToMemory(Array data, IntPtr to, int count) => Marshal.Copy((int[])(object)data, 0, to, count);

			void Copy(ulong from, ulong to, int fromWord, int toWord, int count)
			{
				using Arena arena = new();
				Begin(copyCommand, arena);
				CopyRegion region = new() { Source = (ulong)fromWord * 4, Target = (ulong)toWord * 4, Size = (ulong)count * 4 };
				copyBuffer(copyCommand, from, to, 1, ref region);
				End(copyCommand);
				Submit(copyCommand);
			}

			public void Dispose()
			{
				if (device != IntPtr.Zero)
				{
					waitIdle(device);
					for (int i = cleanup.Count - 1; i >= 0; i--) cleanup[i].destroy(device, cleanup[i].handle, IntPtr.Zero);
					destroyDevice(device, IntPtr.Zero);
				}

				cleanup.Clear();
				if (device != IntPtr.Zero) Marshal.FreeHGlobal(commandArray);
				device = IntPtr.Zero;
			}
		}
#else
		static Device[] FindDevices()
		{
			problem = "not on this platform";
			return Array.Empty<Device>();
		}

		// Never created: there are no devices on this platform.
		public sealed class Session : IDisposable
		{
			public Session(Device target, byte[] spirV, int workGroupSize, Pass[][] runs, Array[] contents, ICollection<int> shared) => throw new NotSupportedException();
			public void Write(int buffer, Array data, int wordOffset, int count) { }
			public void Read(int buffer, uint[] data, int count) { }
			public void Run(int run) { }
			public void Dispose() { }
		}
#endif
	}
}
