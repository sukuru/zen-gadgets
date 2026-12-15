using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ZenGadgets.Native;

internal readonly struct GpuReading
{
    public bool Available { get; init; }
    public string Name { get; init; }
    public string Source { get; init; }
    public double UtilizationPercent { get; init; }
    public double? TemperatureC { get; init; }
    public double MemoryUsedGb { get; init; }
    public double MemoryTotalGb { get; init; }
    public double? PowerWatts { get; init; }
    public int? FanPercent { get; init; }
}

internal sealed class NvmlReader : IDisposable
{
    private const int NVML_SUCCESS = 0;
    private const int NVML_TEMPERATURE_GPU = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlUtilization { public uint gpu; public uint memory; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory { public ulong total; public ulong free; public ulong used; }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlInitDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlShutdownDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetHandleByIndexDelegate(uint index, out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetNameDelegate(IntPtr device, byte[] name, uint length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetUtilizationRatesDelegate(IntPtr device, out NvmlUtilization utilization);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetTemperatureDelegate(IntPtr device, int sensorType, out uint temp);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetMemoryInfoDelegate(IntPtr device, out NvmlMemory memory);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetPowerUsageDelegate(IntPtr device, out uint powerMw);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetFanSpeedDelegate(IntPtr device, out uint speedPercent);

    private IntPtr _libHandle;
    private IntPtr _deviceHandle;
    private bool _initialized;

    private NvmlShutdownDelegate? _shutdown;
    private NvmlDeviceGetUtilizationRatesDelegate? _getUtil;
    private NvmlDeviceGetTemperatureDelegate? _getTemp;
    private NvmlDeviceGetMemoryInfoDelegate? _getMem;
    private NvmlDeviceGetPowerUsageDelegate? _getPower;
    private NvmlDeviceGetFanSpeedDelegate? _getFan;

    public bool IsAvailable => _initialized && _deviceHandle != IntPtr.Zero;
    public string DeviceName { get; private set; } = "NVIDIA GPU";

    public NvmlReader() => TryInitialize();

    private void TryInitialize()
    {
        try
        {
            string[] candidates =
            {
                "nvml.dll",
                Path.Combine(Environment.SystemDirectory, "nvml.dll"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll")
            };

            foreach (string path in candidates)
            {
                if (NativeLibrary.TryLoad(path, out _libHandle))
                    break;
            }
            if (_libHandle == IntPtr.Zero) return;

            var init = GetExport<NvmlInitDelegate>("nvmlInit_v2") ?? GetExport<NvmlInitDelegate>("nvmlInit");
            _shutdown = GetExport<NvmlShutdownDelegate>("nvmlShutdown");
            var getHandle = GetExport<NvmlDeviceGetHandleByIndexDelegate>("nvmlDeviceGetHandleByIndex_v2")
                ?? GetExport<NvmlDeviceGetHandleByIndexDelegate>("nvmlDeviceGetHandleByIndex");
            var getName = GetExport<NvmlDeviceGetNameDelegate>("nvmlDeviceGetName");
            _getUtil = GetExport<NvmlDeviceGetUtilizationRatesDelegate>("nvmlDeviceGetUtilizationRates");
            _getTemp = GetExport<NvmlDeviceGetTemperatureDelegate>("nvmlDeviceGetTemperature");
            _getMem = GetExport<NvmlDeviceGetMemoryInfoDelegate>("nvmlDeviceGetMemoryInfo");
            _getPower = GetExport<NvmlDeviceGetPowerUsageDelegate>("nvmlDeviceGetPowerUsage");
            _getFan = GetExport<NvmlDeviceGetFanSpeedDelegate>("nvmlDeviceGetFanSpeed");

            if (init == null || getHandle == null || init() != NVML_SUCCESS) return;
            _initialized = true;

            if (getHandle(0, out _deviceHandle) != NVML_SUCCESS)
            {
                _deviceHandle = IntPtr.Zero;
                return;
            }

            if (getName != null)
            {
                byte[] buf = new byte[96];
                if (getName(_deviceHandle, buf, (uint)buf.Length) == NVML_SUCCESS)
                {
                    int len = Array.IndexOf(buf, (byte)0);
                    string raw = Encoding.UTF8.GetString(buf, 0, len >= 0 ? len : buf.Length).Trim();
                    if (!string.IsNullOrEmpty(raw))
                        DeviceName = raw.Replace("NVIDIA GeForce ", "").Replace("NVIDIA ", "").Trim();
                }
            }
        }
        catch
        {
            _initialized = false;
            _deviceHandle = IntPtr.Zero;
        }
    }

    private T? GetExport<T>(string name) where T : Delegate
    {
        if (NativeLibrary.TryGetExport(_libHandle, name, out IntPtr ptr))
            return Marshal.GetDelegateForFunctionPointer<T>(ptr);
        return null;
    }

    public GpuReading Read()
    {
        if (!IsAvailable)
            return new GpuReading { Available = false, Name = "GPU", Source = "" };

        double util = 0, memUsed = 0, memTotal = 0;
        double? temp = null, power = null;
        int? fan = null;

        try
        {
            if (_getUtil != null && _getUtil(_deviceHandle, out var u) == NVML_SUCCESS)
                util = Math.Clamp(u.gpu, 0, 100);
            if (_getTemp != null && _getTemp(_deviceHandle, NVML_TEMPERATURE_GPU, out uint t) == NVML_SUCCESS)
                temp = t;
            if (_getMem != null && _getMem(_deviceHandle, out var m) == NVML_SUCCESS)
            {
                memUsed = m.used / (1024.0 * 1024.0 * 1024.0);
                memTotal = m.total / (1024.0 * 1024.0 * 1024.0);
            }
            if (_getPower != null && _getPower(_deviceHandle, out uint p) == NVML_SUCCESS)
                power = p / 1000.0;
            if (_getFan != null && _getFan(_deviceHandle, out uint f) == NVML_SUCCESS)
                fan = (int)Math.Clamp(f, 0, 100);
        }
        catch { }

        return new GpuReading
        {
            Available = true,
            Name = DeviceName,
            Source = "NVML",
            UtilizationPercent = util,
            TemperatureC = temp,
            MemoryUsedGb = memUsed,
            MemoryTotalGb = memTotal,
            PowerWatts = power,
            FanPercent = fan
        };
    }

    public void Dispose()
    {
        try
        {
            if (_initialized)
            {
                _shutdown?.Invoke();
                _initialized = false;
            }
            if (_libHandle != IntPtr.Zero)
            {
                NativeLibrary.Free(_libHandle);
                _libHandle = IntPtr.Zero;
            }
        }
        catch { }
    }
}
