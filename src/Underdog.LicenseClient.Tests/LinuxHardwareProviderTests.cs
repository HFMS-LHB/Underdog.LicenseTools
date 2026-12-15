using System;
using System.IO;
using System.Linq;

using Xunit;

using Client = Underdog.LicenseClient.LicenseClient;

namespace Underdog.LicenseClient.Tests;

public sealed class LinuxHardwareProviderTests : IDisposable
{
    private readonly string _root;

    public LinuxHardwareProviderTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "underdog-linux-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
        }
        catch
        {
            // 测试清理失败不影响结果。
        }
    }

    [Fact]
    public void CollectsMachineIdCpuDiskAndMacFromFakeRoot()
    {
        Write("etc/machine-id", "0123456789abcdef0123456789abcdef\n");
        Write("proc/cpuinfo", """
            processor   : 0
            vendor_id   : GenuineIntel
            cpu family  : 6
            model       : 42
            model name  : Test CPU
            stepping    : 1

            processor   : 1
            vendor_id   : GenuineIntel
            cpu family  : 6
            model       : 42
            model name  : Test CPU
            stepping    : 1
            """);
        Write("proc/self/mounts", "/dev/sda1 / ext4 rw,relatime 0 0\n");
        Write("sys/block/sda/serial", "DISK12345\n");
        Write("sys/class/net/eth0/address", "AA:BB:CC:DD:EE:FF\n");
        Write("sys/class/net/lo/address", "00:00:00:00:00:00\n");
        Write("sys/class/dmi/id/product_uuid", "4C4C4544-0044-3010-8052-B4C04F4E4E31\n");
        Write("sys/class/dmi/id/product_serial", "SYS123\n");
        Write("sys/class/dmi/id/board_serial", "BB123\n");
        Write("sys/class/dmi/id/bios_vendor", "TestVendor\n");
        Write("sys/class/dmi/id/bios_version", "1.0.0\n");

        var provider = new LinuxHardwareProvider(_root);

        var machineId = provider.Read(HardwareComponent.MachineGuid);
        Assert.True(machineId.IsAvailable, machineId.Error);
        Assert.Contains("0123456789ABCDEF", machineId.Value, StringComparison.OrdinalIgnoreCase);

        var cpu = provider.Read(HardwareComponent.Cpu);
        Assert.True(cpu.IsAvailable, cpu.Error);
        Assert.Contains("TEST CPU", cpu.Value, StringComparison.OrdinalIgnoreCase);

        var disk = provider.Read(HardwareComponent.Disk);
        Assert.True(disk.IsAvailable, disk.Error);
        Assert.Contains("DISK12345", disk.Value, StringComparison.OrdinalIgnoreCase);

        var mac = provider.Read(HardwareComponent.Mac);
        Assert.True(mac.IsAvailable, mac.Error);
        Assert.Contains("AABBCCDDEEFF", mac.Value, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("000000000000", mac.Value, StringComparison.Ordinal);

        var uuid = provider.Read(HardwareComponent.SystemUuid);
        Assert.True(uuid.IsAvailable, uuid.Error);
        Assert.Contains("4C4C4544", uuid.Value, StringComparison.OrdinalIgnoreCase);

        var collector = new HardwareCollector(provider);
        var options = new HardwareOptions
        {
            Components = HardwareComponent.MachineGuid | HardwareComponent.Cpu | HardwareComponent.Disk,
        };

        var serialNo = Client.GenSerialNoCore(options, collector);
        Assert.False(string.IsNullOrWhiteSpace(serialNo));

        var detail = Client.GetSerialNoDetail(serialNo);
        Assert.NotNull(detail);
        Assert.Equal(3, detail!.Components.Count);
        Assert.Contains(detail.Components, component => component.Code == "MG");
        Assert.Contains(detail.Components, component => component.Code == "CPU");
        Assert.Contains(detail.Components, component => component.Code == "DISK");
    }

    [Fact]
    public void ResolvesNvmePartitionToParentDisk()
    {
        Write("proc/self/mounts", "/dev/nvme0n1p2 / ext4 rw,relatime 0 0\n");
        Write("sys/block/nvme0n1/serial", "NVME12345\n");

        var provider = new LinuxHardwareProvider(_root);
        var disk = provider.Read(HardwareComponent.Disk);

        Assert.True(disk.IsAvailable, disk.Error);
        Assert.Contains("NVME12345", disk.Value, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UsesDmiFallbacksWhenSerialIsMissing()
    {
        Write("sys/class/dmi/id/board_vendor", "BoardVendor\n");
        Write("sys/class/dmi/id/board_name", "BoardName\n");
        Write("sys/class/dmi/id/bios_vendor", "BiosVendor\n");
        Write("sys/class/dmi/id/bios_version", "2.0.0\n");

        var provider = new LinuxHardwareProvider(_root);

        var board = provider.Read(HardwareComponent.BaseBoard);
        Assert.True(board.IsAvailable, board.Error);
        Assert.Contains("BOARDVENDOR", board.Value, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("BOARDNAME", board.Value, StringComparison.OrdinalIgnoreCase);

        var bios = provider.Read(HardwareComponent.Bios);
        Assert.True(bios.IsAvailable, bios.Error);
        Assert.Contains("BIOSVENDOR", bios.Value, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("2.0.0", bios.Value, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingFilesAreUnavailableAndCannotBuildMachineCode()
    {
        var provider = new LinuxHardwareProvider(_root);
        var collector = new HardwareCollector(provider);

        Assert.False(provider.Read(HardwareComponent.MachineGuid).IsAvailable);
        Assert.False(provider.Read(HardwareComponent.Cpu).IsAvailable);
        Assert.False(provider.Read(HardwareComponent.Disk).IsAvailable);

        Assert.Throws<InvalidOperationException>(
            () => Client.GenSerialNoCore(
                new HardwareOptions { Components = HardwareComponent.MachineGuid },
                collector));
    }

    [Fact]
    public void DockerOverlayRootFallsBackToHostPhysicalBlockDevice()
    {
        Write("etc/machine-id", "abcdef0123456789abcdef0123456789\n");
        Write("proc/self/mounts", "overlay / overlay rw,relatime 0 0\n");
        Write("sys/block/loop0/serial", "LOOPSERIAL\n");
        Write("sys/block/nvme0n1/serial", "HOSTNVME999\n");

        var provider = new LinuxHardwareProvider(_root);
        var disk = provider.Read(HardwareComponent.Disk);

        Assert.True(disk.IsAvailable, disk.Error);
        Assert.Equal("HOSTNVME999", disk.Value);
    }

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        File.WriteAllText(path, content);
    }
}
