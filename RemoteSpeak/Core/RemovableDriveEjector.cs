using System.Runtime.InteropServices;

namespace RemoteSpeak.Core;

/// <summary>一次盘符探测的结果，用于日志诊断。</summary>
/// <param name="Drive">盘符，如 F:</param>
/// <param name="Type">DriveInfo 报告的驱动器类型</param>
/// <param name="BusType">存储总线类型（7 = USB，0 表示没查到）</param>
public readonly record struct DriveCandidate(string Drive, DriveType Type, int BusType)
{
    /// <summary>是否为 USB 总线上的存储设备。</summary>
    public bool IsUsb => BusType == 7;

    /// <summary>是否被系统标记为可移动介质。</summary>
    public bool IsRemovable => Type == DriveType.Removable;

    /// <summary>是否应该处理。USB 总线优先——很多 U 盘会被系统报成固定磁盘。</summary>
    public bool IsTarget => IsUsb || IsRemovable;
}

/// <summary>
/// 探测并弹出可移动磁盘（U 盘 / SD 卡）。
/// </summary>
/// <remarks>
/// 判定不只看 <see cref="DriveType.Removable"/>：大量 U 盘会被 Windows 报告为固定磁盘，
/// 只按 DriveType 过滤会漏掉它们。这里用 IOCTL_STORAGE_QUERY_PROPERTY 查总线类型，
/// USB 总线上的卷一律视为目标；键鼠、摄像头、加密狗不是卷，天然不在枚举范围内。
/// <para/>
/// 弹出优先走资源管理器右键「弹出」同一条路径（IOCTL_STORAGE_EJECT_MEDIA）；
/// 只有它失败时才加锁、卸载、允许取出再试一次，且加锁失败立即放弃，绝不强行卸载。
/// </remarks>
public static class RemovableDriveEjector
{
    const uint GENERIC_READ = 0x80000000;
    const uint GENERIC_WRITE = 0x40000000;
    const uint FILE_SHARE_READ = 0x00000001;
    const uint FILE_SHARE_WRITE = 0x00000002;
    const uint OPEN_EXISTING = 3;

    const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;
    const uint IOCTL_STORAGE_GET_DEVICE_NUMBER = 0x002D1080;
    const uint FSCTL_LOCK_VOLUME = 0x00090018;
    const uint FSCTL_DISMOUNT_VOLUME = 0x00090020;
    const uint IOCTL_STORAGE_MEDIA_REMOVAL = 0x002D4804;
    const uint IOCTL_STORAGE_EJECT_MEDIA = 0x002D4808;

    const int ERROR_SHARING_VIOLATION = 32;

    static readonly IntPtr InvalidHandle = new(-1);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode,
        IntPtr lpInBuffer, uint nInBufferSize, IntPtr lpOutBuffer, uint nOutBufferSize,
        out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr hObject);

    /// <summary>枚举所有盘符，并带上驱动器类型与总线类型，供诊断日志使用。</summary>
    public static IReadOnlyList<DriveCandidate> Probe()
    {
        if (!OperatingSystem.IsWindows()) return Array.Empty<DriveCandidate>();

        var list = new List<DriveCandidate>();

        foreach (var drive in DriveInfo.GetDrives())
        {
            var name = drive.Name.TrimEnd('\\');
            DriveType type;
            bool ready;

            try
            {
                type = drive.DriveType;
                ready = type == DriveType.Removable ? drive.IsReady : true;
            }
            catch (IOException) { continue; }              // 空读卡器
            catch (UnauthorizedAccessException) { continue; }

            if (!ready) continue;
            if (type is not (DriveType.Removable or DriveType.Fixed)) continue;

            list.Add(new DriveCandidate(name, type, QueryBusType(name)));
        }

        return list;
    }

    /// <summary>查询卷所在存储设备的总线类型；失败返回 0。</summary>
    public static int QueryBusType(string drive)
    {
        if (!OperatingSystem.IsWindows()) return 0;

        var handle = CreateFileW(@"\\.\" + drive, 0,
            FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);

        if (handle == InvalidHandle) return 0;

        try
        {
            // STORAGE_PROPERTY_QUERY { PropertyId = StorageDeviceProperty(0), QueryType = PropertyStandardQuery(0) }
            var query = Marshal.AllocHGlobal(12);
            var buffer = Marshal.AllocHGlobal(1024);
            try
            {
                Marshal.Copy(new byte[12], 0, query, 12);

                if (!DeviceIoControl(handle, IOCTL_STORAGE_QUERY_PROPERTY,
                        query, 12, buffer, 1024, out _, IntPtr.Zero))
                    return 0;

                // STORAGE_DEVICE_DESCRIPTOR.BusType 位于偏移 28
                return Marshal.ReadInt32(buffer, 28);
            }
            finally
            {
                Marshal.FreeHGlobal(query);
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>列出这次要处理的盘符。</summary>
    public static IReadOnlyList<string> FindTargets(bool allRemovable, char fixedLetter)
    {
        if (!OperatingSystem.IsWindows()) return Array.Empty<string>();

        if (!allRemovable)
        {
            var name = char.ToUpperInvariant(fixedLetter) + ":";
            return DriveInfo.GetDrives().Any(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ? [name]
                : [];
        }

        return Probe().Where(x => x.IsTarget).Select(x => x.Drive).ToList();
    }

    /// <summary>把探测结果拼成一行，写进日志用。</summary>
    public static string Describe()
    {
        var candidates = Probe();
        if (candidates.Count == 0) return "没有找到任何磁盘";

        return string.Join("；", candidates.Select(x =>
            x.Drive + "（" + x.Type + "，总线 " + BusTypeName(x.BusType) + (x.IsTarget ? "，目标" : "") + "）"));
    }

    static string BusTypeName(int busType) => busType switch
    {
        0 => "未知",
        1 => "SCSI",
        2 => "ATAPI",
        3 => "ATA",
        4 => "1394",
        5 => "SSA",
        6 => "光纤",
        7 => "USB",
        8 => "RAID",
        9 => "iSCSI",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        14 => "虚拟",
        15 => "文件支持",
        16 => "存储空间",
        17 => "NVMe",
        _ => busType.ToString(),
    };

    /// <summary>弹出所有目标盘。</summary>
    public static IReadOnlyList<EjectResult> EjectAll(bool allRemovable, char fixedLetter)
        => FindTargets(allRemovable, fixedLetter).Select(Eject).ToList();

    /// <summary>弹出一个盘。</summary>
    public static EjectResult Eject(string drive)
    {
        if (!OperatingSystem.IsWindows())
            return new EjectResult(drive, "", false, "仅支持 Windows");

        var label = SafeLabel(drive);

        var handle = CreateFileW(@"\\.\" + drive,
            GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);

        if (handle == InvalidHandle)
        {
            var err = Marshal.GetLastWin32Error();
            return new EjectResult(drive, label, false,
                err == ERROR_SHARING_VIOLATION
                    ? "有文件正在使用（错误码 32）"
                    : "打不开卷（错误码 " + err + "）");
        }

        try
        {
            // 第一步：直接弹，等价于资源管理器右键「弹出」。
            if (Control(handle, IOCTL_STORAGE_EJECT_MEDIA))
                return new EjectResult(drive, label, true, "");

            var firstError = Marshal.GetLastWin32Error();

            // 第二步：加锁 → 卸载 → 允许取出 → 再弹。
            // 加锁失败说明盘里有文件被打开，此时放弃，绝不强行卸载（会丢数据）。
            if (!Control(handle, FSCTL_LOCK_VOLUME))
            {
                var lockError = Marshal.GetLastWin32Error();
                return new EjectResult(drive, label, false,
                    lockError == ERROR_SHARING_VIOLATION || firstError == ERROR_SHARING_VIOLATION
                        ? "有文件正在使用"
                        : "无法锁定卷（错误码 " + lockError + "）");
            }

            if (!Control(handle, FSCTL_DISMOUNT_VOLUME))
                return new EjectResult(drive, label, false, "卸载卷失败（错误码 " + Marshal.GetLastWin32Error() + "）");

            AllowRemoval(handle);

            if (!Control(handle, IOCTL_STORAGE_EJECT_MEDIA))
                return new EjectResult(drive, label, false,
                    "设备不支持弹出（错误码 " + Marshal.GetLastWin32Error() + "）");

            return new EjectResult(drive, label, true, "");
        }
        catch (Exception ex)
        {
            return new EjectResult(drive, label, false, ex.Message);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    static bool Control(IntPtr handle, uint code)
        => DeviceIoControl(handle, code, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);

    static void AllowRemoval(IntPtr handle)
    {
        var buffer = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            Marshal.WriteInt32(buffer, 0);            // PREVENT_MEDIA_REMOVAL.Prevent = FALSE
            DeviceIoControl(handle, IOCTL_STORAGE_MEDIA_REMOVAL,
                buffer, sizeof(int), IntPtr.Zero, 0, out _, IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    static string SafeLabel(string drive)
    {
        try
        {
            return DriveInfo.GetDrives()
                .FirstOrDefault(d => d.Name.Equals(drive, StringComparison.OrdinalIgnoreCase))
                ?.VolumeLabel ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }
}
