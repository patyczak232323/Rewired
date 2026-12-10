#if !UNITY_5_3_OR_NEWER || UNITY_EDITOR || UNITY_STANDALONE
#define REWIRED_OPENCL
#endif

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace DLS.Simulation
{
	// The small part of OpenCL that GpuSimulator needs. The library comes with the graphics
	// driver (NVIDIA, AMD and Intel all ship it), so it is loaded by hand and may be missing:
	// then there are simply no devices. Not available on Android and WebGL.
	internal static class OpenCl
	{
		public sealed class Device
		{
			public string Name;
			internal IntPtr Handle;
			internal IntPtr Platform;
			internal bool SharesSystemMemory;
			public int MaxWorkGroupSize;
			// Rough measure for putting the fastest device first.
			internal long Score;
		}

		public const ulong MemReadWrite = 1;
		public const ulong MemReadOnly = 4;
		public const ulong MemCopyHostPtr = 32;

		static readonly object sync = new();
		static Device[] devices;

		// All GPUs, fastest first. The first call loads the drivers and can take a moment.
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
					}
					catch (Exception)
					{
						devices = Array.Empty<Device>(); // no OpenCL on this computer, or a broken driver
					}

					return devices;
				}
			}
		}

#if REWIRED_OPENCL
		const ulong DeviceTypeGpu = 4;
		const ulong DeviceTypeAll = 0xFFFFFFFF;
		const uint DeviceMaxComputeUnits = 0x1002;
		const uint DeviceMaxWorkGroupSize = 0x1004;
		const uint DeviceMaxClockFrequency = 0x100C;
		const uint DeviceAvailable = 0x1027;
		const uint DeviceCompilerAvailable = 0x1028;
		const uint DeviceName = 0x102B;
		const uint DeviceBoardName = 0x4038; // AMD only: its device name is a code like gfx1030
		const uint DeviceHostUnifiedMemory = 0x1035;
		const uint ProgramBuildLog = 0x1183;
		const uint KernelWorkGroupSize = 0x11B0;

		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetIds(uint count, [Out] IntPtr[] ids, out uint available);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetDeviceIds(IntPtr platform, ulong type, uint count, [Out] IntPtr[] ids, out uint available);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetInfo(IntPtr handle, uint name, UIntPtr size, [Out] byte[] value, out UIntPtr length);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetInfo2(IntPtr handle, IntPtr device, uint name, UIntPtr size, [Out] byte[] value, out UIntPtr length);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateContextFn(IntPtr[] properties, uint count, IntPtr[] devices, IntPtr notify, IntPtr user, out int error);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateQueueFn(IntPtr context, IntPtr device, ulong properties, out int error);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateProgramFn(IntPtr context, uint count, IntPtr[] sources, UIntPtr[] lengths, out int error);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int BuildProgramFn(IntPtr program, uint count, IntPtr[] devices, [MarshalAs(UnmanagedType.LPStr)] string options, IntPtr notify, IntPtr user);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateKernelFn(IntPtr program, [MarshalAs(UnmanagedType.LPStr)] string name, out int error);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateBufferFn(IntPtr context, ulong flags, UIntPtr size, IntPtr host, out int error);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetKernelArgFn(IntPtr kernel, uint index, UIntPtr size, ref IntPtr value);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetKernelArgIntFn(IntPtr kernel, uint index, UIntPtr size, ref int value);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int TransferFn(IntPtr queue, IntPtr buffer, uint blocking, UIntPtr offset, UIntPtr size, IntPtr data, uint waitCount, IntPtr wait, IntPtr finished);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int RunKernelFn(IntPtr queue, IntPtr kernel, uint dimensions, IntPtr offset, UIntPtr[] global, UIntPtr[] local, uint waitCount, IntPtr wait, IntPtr finished);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int HandleFn(IntPtr handle);

		static IntPtr library;
		static GetIds getPlatformIds;
		static GetDeviceIds getDeviceIds;
		static GetInfo getDeviceInfo;
		static GetInfo2 getBuildInfo;
		static GetInfo2 getKernelWorkGroupInfo;
		static CreateContextFn createContext;
		static CreateQueueFn createQueue;
		static CreateProgramFn createProgram;
		static BuildProgramFn buildProgram;
		static CreateKernelFn createKernel;
		static CreateBufferFn createBuffer;
		static SetKernelArgFn setKernelArg;
		static SetKernelArgIntFn setKernelArgInt;
		static TransferFn readBuffer;
		static TransferFn writeBuffer;
		static RunKernelFn runKernel;
		static HandleFn releaseBuffer;
		static HandleFn releaseKernel;
		static HandleFn releaseProgram;
		static HandleFn releaseQueue;
		static HandleFn releaseContext;

		[DllImport("kernel32", EntryPoint = "LoadLibraryA", CharSet = CharSet.Ansi)] static extern IntPtr WindowsLoad(string name);
		[DllImport("kernel32", EntryPoint = "GetProcAddress", CharSet = CharSet.Ansi)] static extern IntPtr WindowsSymbol(IntPtr library, string name);
		[DllImport("libdl.so.2", EntryPoint = "dlopen")] static extern IntPtr LinuxLoad(string name, int flags);
		[DllImport("libdl.so.2", EntryPoint = "dlsym")] static extern IntPtr LinuxSymbol(IntPtr library, string name);
		[DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlopen")] static extern IntPtr MacLoad(string name, int flags);
		[DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlsym")] static extern IntPtr MacSymbol(IntPtr library, string name);

		static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
		static bool IsMac => RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

		static bool Load()
		{
			if (IsWindows) library = WindowsLoad("OpenCL.dll");
			else if (IsMac) library = MacLoad("/System/Library/Frameworks/OpenCL.framework/OpenCL", 2);
			else
			{
				library = LinuxLoad("libOpenCL.so.1", 2);
				if (library == IntPtr.Zero) library = LinuxLoad("libOpenCL.so", 2);
			}

			if (library == IntPtr.Zero) return false;

			getPlatformIds = Get<GetIds>("clGetPlatformIDs");
			getDeviceIds = Get<GetDeviceIds>("clGetDeviceIDs");
			getDeviceInfo = Get<GetInfo>("clGetDeviceInfo");
			getBuildInfo = Get<GetInfo2>("clGetProgramBuildInfo");
			getKernelWorkGroupInfo = Get<GetInfo2>("clGetKernelWorkGroupInfo");
			createContext = Get<CreateContextFn>("clCreateContext");
			createQueue = Get<CreateQueueFn>("clCreateCommandQueue");
			createProgram = Get<CreateProgramFn>("clCreateProgramWithSource");
			buildProgram = Get<BuildProgramFn>("clBuildProgram");
			createKernel = Get<CreateKernelFn>("clCreateKernel");
			createBuffer = Get<CreateBufferFn>("clCreateBuffer");
			setKernelArg = Get<SetKernelArgFn>("clSetKernelArg");
			setKernelArgInt = Get<SetKernelArgIntFn>("clSetKernelArg");
			readBuffer = Get<TransferFn>("clEnqueueReadBuffer");
			writeBuffer = Get<TransferFn>("clEnqueueWriteBuffer");
			runKernel = Get<RunKernelFn>("clEnqueueNDRangeKernel");
			releaseBuffer = Get<HandleFn>("clReleaseMemObject");
			releaseKernel = Get<HandleFn>("clReleaseKernel");
			releaseProgram = Get<HandleFn>("clReleaseProgram");
			releaseQueue = Get<HandleFn>("clReleaseCommandQueue");
			releaseContext = Get<HandleFn>("clReleaseContext");
			return true;
		}

		static T Get<T>(string name) where T : Delegate
		{
			IntPtr address = IsWindows ? WindowsSymbol(library, name) : IsMac ? MacSymbol(library, name) : LinuxSymbol(library, name);
			if (address == IntPtr.Zero) throw new EntryPointNotFoundException(name);
			return Marshal.GetDelegateForFunctionPointer<T>(address);
		}

		static Device[] FindDevices()
		{
			if (!Load()) return Array.Empty<Device>();
			if (getPlatformIds(0, null, out uint platformCount) != 0 || platformCount == 0) return Array.Empty<Device>();

			IntPtr[] platforms = new IntPtr[platformCount];
			Check(getPlatformIds(platformCount, platforms, out _), "clGetPlatformIDs");

			// Processors can run OpenCL too; that is only useful to test without a graphics card.
			bool anyDevice = Environment.GetEnvironmentVariable("REWIRED_OPENCL_ANY_DEVICE") == "1";
			ulong type = anyDevice ? DeviceTypeAll : DeviceTypeGpu;

			List<Device> found = new();
			foreach (IntPtr platform in platforms)
			{
				if (getDeviceIds(platform, type, 0, null, out uint count) != 0 || count == 0) continue;
				IntPtr[] ids = new IntPtr[count];
				if (getDeviceIds(platform, type, count, ids, out _) != 0) continue;

				foreach (IntPtr id in ids)
				{
					if (InfoNumber(id, DeviceAvailable) == 0 || InfoNumber(id, DeviceCompilerAvailable) == 0) continue;
					bool shared = InfoNumber(id, DeviceHostUnifiedMemory) != 0;
					found.Add(new Device
					{
						Handle = id,
						Platform = platform,
						Name = NameOf(id),
						SharesSystemMemory = shared,
						MaxWorkGroupSize = (int)Math.Min(InfoNumber(id, DeviceMaxWorkGroupSize), 1 << 16),
						Score = InfoNumber(id, DeviceMaxComputeUnits) * InfoNumber(id, DeviceMaxClockFrequency)
					});
				}
			}

			// A graphics card before graphics built into the processor, then by size. One device
			// can be offered by two drivers (e.g. Mesa and the vendor's); keep the first.
			found.Sort((a, b) => a.SharesSystemMemory != b.SharesSystemMemory
				? a.SharesSystemMemory.CompareTo(b.SharesSystemMemory)
				: b.Score.CompareTo(a.Score));

			Dictionary<string, int> seen = new();
			foreach (Device device in found)
			{
				seen.TryGetValue(device.Name, out int n);
				seen[device.Name] = n + 1;
				if (n > 0) device.Name += $" #{n + 1}";
			}

			return found.ToArray();
		}

		static byte[] Info(IntPtr device, uint name)
		{
			if (getDeviceInfo(device, name, UIntPtr.Zero, null, out UIntPtr length) != 0) return Array.Empty<byte>();
			byte[] value = new byte[(int)length];
			return getDeviceInfo(device, name, length, value, out _) == 0 ? value : Array.Empty<byte>();
		}

		static string InfoText(IntPtr device, uint name) => Encoding.UTF8.GetString(Info(device, name)).Trim('\0', ' ');

		static string NameOf(IntPtr device)
		{
			string board = InfoText(device, DeviceBoardName);
			return board.Length > 0 ? board : InfoText(device, DeviceName);
		}

		static long InfoNumber(IntPtr device, uint name)
		{
			byte[] value = Info(device, name);
			return value.Length >= 8 ? BitConverter.ToInt64(value, 0) : value.Length >= 4 ? BitConverter.ToUInt32(value, 0) : 0;
		}

		static void Check(int error, string what)
		{
			if (error != 0) throw new InvalidOperationException($"{what} failed (OpenCL error {error})");
		}

		// One device with one program, its command queue and the buffers made for it.
		public sealed class Session : IDisposable
		{
			readonly Device device;
			IntPtr context;
			IntPtr queue;
			IntPtr program;
			IntPtr kernel;
			readonly List<IntPtr> buffers = new();
			readonly UIntPtr[] globalSize = new UIntPtr[1];
			readonly UIntPtr[] localSize = new UIntPtr[1];

			public Session(Device device, string source, string kernelName)
			{
				this.device = device;
				try
				{
					IntPtr[] handles = { device.Handle };
					context = createContext(new[] { (IntPtr)0x1084, device.Platform, IntPtr.Zero }, 1, handles, IntPtr.Zero, IntPtr.Zero, out int error);
					Check(error, "clCreateContext");
					queue = createQueue(context, device.Handle, 0, out error);
					Check(error, "clCreateCommandQueue");

					IntPtr text = Marshal.StringToHGlobalAnsi(source);
					try
					{
						program = createProgram(context, 1, new[] { text }, new[] { (UIntPtr)source.Length }, out error);
					}
					finally
					{
						Marshal.FreeHGlobal(text);
					}

					Check(error, "clCreateProgramWithSource");
					error = buildProgram(program, 1, handles, "", IntPtr.Zero, IntPtr.Zero);
					if (error != 0) throw new InvalidOperationException("the GPU program did not compile: " + BuildLog());
					kernel = createKernel(program, kernelName, out error);
					Check(error, "clCreateKernel");
				}
				catch
				{
					Dispose();
					throw;
				}
			}

			string BuildLog()
			{
				getBuildInfo(program, device.Handle, ProgramBuildLog, UIntPtr.Zero, null, out UIntPtr length);
				byte[] log = new byte[(int)length];
				getBuildInfo(program, device.Handle, ProgramBuildLog, length, log, out _);
				return Encoding.UTF8.GetString(log).Trim('\0', ' ', '\n');
			}

			public int KernelMaxWorkGroupSize
			{
				get
				{
					byte[] value = new byte[IntPtr.Size];
					int error = getKernelWorkGroupInfo(kernel, device.Handle, KernelWorkGroupSize, (UIntPtr)value.Length, value, out _);
					Check(error, "clGetKernelWorkGroupInfo");
					return (int)(IntPtr.Size == 8 ? BitConverter.ToInt64(value, 0) : BitConverter.ToInt32(value, 0));
				}
			}

			public IntPtr CreateBuffer(Array data, bool readOnly)
			{
				GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
				try
				{
					IntPtr buffer = createBuffer(context, (readOnly ? MemReadOnly : MemReadWrite) | MemCopyHostPtr, (UIntPtr)Buffer.ByteLength(data), pin.AddrOfPinnedObject(), out int error);
					Check(error, "clCreateBuffer");
					buffers.Add(buffer);
					return buffer;
				}
				finally
				{
					pin.Free();
				}
			}

			public void SetBuffer(int index, IntPtr buffer) => Check(setKernelArg(kernel, (uint)index, (UIntPtr)IntPtr.Size, ref buffer), "clSetKernelArg");
			public void SetInt(int index, int value) => Check(setKernelArgInt(kernel, (uint)index, (UIntPtr)4, ref value), "clSetKernelArg");

			public void Write(IntPtr buffer, uint[] data, int byteOffset, int count) => Transfer(writeBuffer, buffer, data, byteOffset, count, "clEnqueueWriteBuffer");
			public void Read(IntPtr buffer, uint[] data, int count) => Transfer(readBuffer, buffer, data, 0, count, "clEnqueueReadBuffer");

			void Transfer(TransferFn transfer, IntPtr buffer, uint[] data, int byteOffset, int count, string name)
			{
				GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
				try
				{
					Check(transfer(queue, buffer, 1, (UIntPtr)byteOffset, (UIntPtr)(count * 4), pin.AddrOfPinnedObject(), 0, IntPtr.Zero, IntPtr.Zero), name);
				}
				finally
				{
					pin.Free();
				}
			}

			public void Run(int workItems, int workGroup)
			{
				globalSize[0] = (UIntPtr)workItems;
				localSize[0] = (UIntPtr)workGroup;
				Check(runKernel(queue, kernel, 1, IntPtr.Zero, globalSize, localSize, 0, IntPtr.Zero, IntPtr.Zero), "clEnqueueNDRangeKernel");
			}

			public void Dispose()
			{
				foreach (IntPtr buffer in buffers) releaseBuffer(buffer);
				buffers.Clear();
				if (kernel != IntPtr.Zero) releaseKernel(kernel);
				if (program != IntPtr.Zero) releaseProgram(program);
				if (queue != IntPtr.Zero) releaseQueue(queue);
				if (context != IntPtr.Zero) releaseContext(context);
				kernel = program = queue = context = IntPtr.Zero;
			}
		}
#else
		static Device[] FindDevices() => Array.Empty<Device>();

		// Never created: there are no devices on this platform.
		public sealed class Session : IDisposable
		{
			public Session(Device device, string source, string kernelName) => throw new NotSupportedException();
			public int KernelMaxWorkGroupSize => 0;
			public IntPtr CreateBuffer(Array data, bool readOnly) => IntPtr.Zero;
			public void SetBuffer(int index, IntPtr buffer) { }
			public void SetInt(int index, int value) { }
			public void Write(IntPtr buffer, uint[] data, int byteOffset, int count) { }
			public void Read(IntPtr buffer, uint[] data, int count) { }
			public void Run(int workItems, int workGroup) { }
			public void Dispose() { }
		}
#endif
	}
}
