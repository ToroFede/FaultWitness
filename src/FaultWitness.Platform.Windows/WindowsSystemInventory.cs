using System.Collections.ObjectModel;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using FaultWitness.Core;

namespace FaultWitness.Platform.Windows;
public sealed record WindowsInventoryRow(IReadOnlyDictionary<string, object?> Values);
public interface IWindowsInventoryDataSource { Task<IReadOnlyList<WindowsInventoryRow>> QueryAsync(string wmiNamespace,string query,CancellationToken token); Task<IReadOnlyDictionary<string,object?>> ReadRegistryAsync(string subKey,IReadOnlyList<string> names,CancellationToken token); }

public sealed partial class WindowsSystemInventory
{
 public const string InventoryGroupOperatingSystem="InventoryGroupOperatingSystem", InventoryGroupProcessorMemory="InventoryGroupProcessorMemory", InventoryGroupGraphics="InventoryGroupGraphics", InventoryGroupFirmware="InventoryGroupFirmware", InventoryGroupStorage="InventoryGroupStorage", InventoryGroupDrivers="InventoryGroupDrivers";
 private readonly IWindowsInventoryDataSource source;
 private readonly IWindowsInventoryNativeSource? nativeSource;
 public WindowsSystemInventory(IWindowsInventoryDataSource? source=null)
  : this(source ?? new ManagementInventoryDataSource(), source is null ? new WindowsInventoryNativeSource() : null) { }
 internal WindowsSystemInventory(IWindowsInventoryDataSource source, IWindowsInventoryNativeSource? nativeSource)
 {
  this.source = source;
  this.nativeSource = nativeSource;
 }
 public async Task<SystemInventorySnapshot> GetAsync(CancellationToken token)
 {
  token.ThrowIfCancellationRequested();
  var os=Read(InventoryGroupOperatingSystem,"os",["InventoryOperatingSystem","InventoryDisplayVersion","InventoryBuildNumber","InventoryArchitecture","InventoryProcessArchitecture"],"SELECT Caption,BuildNumber,OSArchitecture,Version FROM Win32_OperatingSystem",r=>[V("InventoryOperatingSystem",r,"Caption"),V("InventoryBuildNumber",r,"BuildNumber"),V("InventoryArchitecture",r,"OSArchitecture"),new InventoryField("InventoryProcessArchitecture",RuntimeInformation.ProcessArchitecture.ToString())],token);
  var cpu=Read(InventoryGroupProcessorMemory,"processor",["InventoryProcessor","InventoryProcessorCores","InventoryProcessorLogical","InventoryMemoryGiB","InventoryComputerManufacturer","InventoryComputerModel"],"SELECT Name,NumberOfCores,NumberOfLogicalProcessors FROM Win32_Processor",r=>[V("InventoryProcessor",r,"Name"),V("InventoryProcessorCores",r,"NumberOfCores"),V("InventoryProcessorLogical",r,"NumberOfLogicalProcessors")],token);
  var computer=Query("SELECT Manufacturer,Model,TotalPhysicalMemory FROM Win32_ComputerSystem",token);
  var gpu=Read(InventoryGroupGraphics,"gpu",["InventoryGraphicsName","InventoryGraphicsVendor","InventoryGraphicsDriverVersion","InventoryGraphicsDriverDate"],"SELECT Name,AdapterCompatibility,DriverVersion,DriverDate FROM Win32_VideoController",r=>[V("InventoryGraphicsName",r,"Name"),V("InventoryGraphicsVendor",r,"AdapterCompatibility"),V("InventoryGraphicsDriverVersion",r,"DriverVersion"),Date("InventoryGraphicsDriverDate",r,"DriverDate")],token);
  var board=Read(InventoryGroupFirmware,"board",["InventoryBoardManufacturer","InventoryBoardModel","InventoryBiosVendor","InventoryBiosVersion","InventoryBiosDate"],"SELECT Manufacturer,Product FROM Win32_BaseBoard",r=>[V("InventoryBoardManufacturer",r,"Manufacturer"),V("InventoryBoardModel",r,"Product")],token);
  var bios=Query("SELECT Manufacturer,SMBIOSBIOSVersion,ReleaseDate FROM Win32_BIOS",token);
  var disk=Read(InventoryGroupStorage,"disk",["InventoryStorageModel","InventoryStorageCapacityGiB","InventoryStorageMedia","InventoryStorageBus","InventoryStorageFirmware"],"SELECT Model,Size,MediaType,InterfaceType,FirmwareRevision FROM Win32_DiskDrive",r=>[V("InventoryStorageModel",r,"Model"),Size("InventoryStorageCapacityGiB",r,"Size"),V("InventoryStorageMedia",r,"MediaType"),V("InventoryStorageBus",r,"InterfaceType"),V("InventoryStorageFirmware",r,"FirmwareRevision")],token);
  var drivers=Read(InventoryGroupDrivers,"driver",["InventoryDriverName","InventoryDriverProvider","InventoryDriverVersion","InventoryDriverDate","InventoryDriverCategory"],"SELECT DeviceName,DriverProviderName,DriverVersion,DriverDate,DeviceClass FROM Win32_PnPSignedDriver WHERE DeviceName IS NOT NULL AND (DeviceClass='DISPLAY' OR DeviceClass='MEDIA' OR DeviceClass='SCSIAdapter' OR DeviceClass='HDC')",r=>[V("InventoryDriverName",r,"DeviceName"),V("InventoryDriverProvider",r,"DriverProviderName"),V("InventoryDriverVersion",r,"DriverVersion"),Date("InventoryDriverDate",r,"DriverDate"),V("InventoryDriverCategory",r,"DeviceClass")],token);
  var supplemental = ReadSupplementalAsync(token);
  await Task.WhenAll(os,cpu,computer,gpu,board,bios,disk,drivers,supplemental).ConfigureAwait(false);
  return new SystemInventorySnapshot([
   Put(Put(await Registry(await os,token).ConfigureAwait(false),"InventoryArchitecture",RuntimeInformation.OSArchitecture.ToString(), source: ".NET RuntimeInformation"),"InventoryProcessArchitecture",RuntimeInformation.ProcessArchitecture.ToString(), source: ".NET RuntimeInformation"),
   Computer(await cpu,await computer),await gpu,Bios(await board,await bios),await disk,
   (await drivers) with { NoteKey = "InventoryDriversNote" }, ..await supplemental]);
 }
 private async Task<InventoryGroup> Read(string key, string id, string[] expected, string query, Func<WindowsInventoryRow,IEnumerable<InventoryField>> map, CancellationToken token)
 {
  var result = await Query(query, token).ConfigureAwait(false);
  var group = result.Rows.Count == 0 ? Fail(key,id,expected,result.State == InventoryAvailability.Available ? InventoryAvailability.Unavailable : result.State)
   : new(key,result.Rows.Select((r,i)=>new InventoryDevice(id+i,Complete(map(r),expected))).ToList());
  return group with { Source = WmiClass(query), IsPartial = result.IsPartial, Availability = result.State };
 }
 private const int InventoryRowLimit = 2048;
 private sealed record QueryResult(IReadOnlyList<WindowsInventoryRow> Rows, InventoryAvailability State, bool IsPartial = false);
 private async Task<QueryResult> Query(string query,CancellationToken token,string wmiNamespace=@"root\CIMV2", int limit=64)
 {
  using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
  timeout.CancelAfter(TimeSpan.FromSeconds(5));
  try { var rows=await source.QueryAsync(wmiNamespace,query,timeout.Token).WaitAsync(TimeSpan.FromSeconds(5),token).ConfigureAwait(false); return new(rows.Take(limit).ToArray(),InventoryAvailability.Available,rows.Count>limit); }
  catch(OperationCanceledException) when(token.IsCancellationRequested) { throw; }
  catch(Exception e) when(Expected(e)) { return new([],FailureState(e)); }
 }
 private static bool Expected(Exception e) => e is OperationCanceledException or TimeoutException or UnauthorizedAccessException or SecurityException or PlatformNotSupportedException or ManagementException or COMException or IOException or InvalidOperationException;
 private static InventoryAvailability FailureState(Exception e) => e switch {
  UnauthorizedAccessException or SecurityException => InventoryAvailability.AccessDenied,
  ManagementException { ErrorCode: ManagementStatus.AccessDenied } => InventoryAvailability.AccessDenied,
  COMException c when (c.HResult & 0xffff) is 5 or 0x1003 => InventoryAvailability.AccessDenied,
  PlatformNotSupportedException => InventoryAvailability.NotSupported,
  ManagementException { ErrorCode: ManagementStatus.InvalidClass or ManagementStatus.InvalidNamespace or ManagementStatus.NotSupported } => InventoryAvailability.NotSupported,
  _ => InventoryAvailability.Unavailable
 };
 private async Task<InventoryGroup> Registry(InventoryGroup g,CancellationToken token)
 {
  using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(5));
  const string key = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
  try { var values=await source.ReadRegistryAsync(key,["DisplayVersion"],timeout.Token).WaitAsync(TimeSpan.FromSeconds(5),token).ConfigureAwait(false); return Put(g,"InventoryDisplayVersion",values.TryGetValue("DisplayVersion",out var v)?v?.ToString():null, source: @"HKLM\" + key); }
  catch(OperationCanceledException) when(token.IsCancellationRequested) { throw; }
  catch(Exception e) when(Expected(e)) { return Put(g,"InventoryDisplayVersion",null,FailureState(e)); }
 }
 private static InventoryGroup Computer(InventoryGroup g,QueryResult result)
 {
  var r=result.Rows.Count == 0 ? null : result.Rows[0];
  return Put(Put(Put(g,"InventoryComputerManufacturer",r is null?null:S(r,"Manufacturer"),result.State,"Win32_ComputerSystem"),"InventoryComputerModel",r is null?null:S(r,"Model"),result.State,"Win32_ComputerSystem"),"InventoryMemoryGiB",r is null?null:Size("x",r,"TotalPhysicalMemory").Value,result.State,"Win32_ComputerSystem");
 }
 private static InventoryGroup Bios(InventoryGroup g,QueryResult result)
 {
  var r=result.Rows.Count == 0 ? null : result.Rows[0];
  return Put(Put(Put(g,"InventoryBiosVendor",r is null?null:S(r,"Manufacturer"),result.State,"Win32_BIOS"),"InventoryBiosVersion",r is null?null:S(r,"SMBIOSBIOSVersion"),result.State,"Win32_BIOS"),"InventoryBiosDate",r is null?null:Date("x",r,"ReleaseDate").Value,result.State,"Win32_BIOS");
 }
 private static InventoryGroup Put(InventoryGroup g,string k,string? v,InventoryAvailability a=InventoryAvailability.Available,string? source=null)
 {
  var f=new InventoryField(k,string.IsNullOrWhiteSpace(v)?null:v,a==InventoryAvailability.Available&&string.IsNullOrWhiteSpace(v)?InventoryAvailability.Unavailable:a) { Source = source };
  return g with { Devices = g.Devices.Select(d=>d with { Fields = d.Fields.Any(x=>x.Key==k)?d.Fields.Select(x=>x.Key==k?f:x).ToArray():[..d.Fields,f] }).ToArray() };
 }
 private static List<InventoryField> Complete(IEnumerable<InventoryField> fs,string[] es){var d=fs.ToDictionary(x=>x.Key,StringComparer.OrdinalIgnoreCase);return es.Select(k=>d.TryGetValue(k,out var f)?f:new InventoryField(k,null,InventoryAvailability.Unavailable)).ToList();}
 private static InventoryGroup Fail(string k,string id,string[] fs,InventoryAvailability a)=>new(k,[new InventoryDevice(id,fs.Select(f=>new InventoryField(f,null,a)).ToList())]);
 private static string? S(WindowsInventoryRow r,string k)=>r.Values.TryGetValue(k,out var x)?x?.ToString():null;
 private static InventoryField V(string k,WindowsInventoryRow r,string s){var v=S(r,s);return new(k,string.IsNullOrWhiteSpace(v)?null:v,string.IsNullOrWhiteSpace(v)?InventoryAvailability.Unavailable:InventoryAvailability.Available);}
 private static InventoryField Size(string k,WindowsInventoryRow r,string s){var v=S(r,s);return long.TryParse(v,NumberStyles.Integer,CultureInfo.InvariantCulture,out var n)&&n>0?new(k,(n/1073741824d).ToString("0.##",CultureInfo.InvariantCulture)):new(k,null,InventoryAvailability.Unavailable);}
 private static InventoryField Date(string k,WindowsInventoryRow r,string s)
 {
  var v=S(r,s);
  return v is {Length:>=8} && DateTime.TryParseExact(v[..8],"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)
   ?new(k,d.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)):new(k,null,InventoryAvailability.Unavailable);
 }
}
internal sealed class ManagementInventoryDataSource : IWindowsInventoryDataSource
{
    public Task<IReadOnlyList<WindowsInventoryRow>> QueryAsync(string wmiNamespace, string query, CancellationToken token) =>
        Task.Run<IReadOnlyList<WindowsInventoryRow>>(() =>
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            token.ThrowIfCancellationRequested();
            using var search = new ManagementObjectSearcher(new ManagementScope(wmiNamespace), new ObjectQuery(query),
                new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(3), Rewindable = false });
            using var results = search.Get();
            var names = query[6..query.IndexOf(" FROM ", StringComparison.OrdinalIgnoreCase)].Split(',').Select(name => name.Trim()).ToArray();
            var maxRows = query.Contains("Win32_Service", StringComparison.Ordinal) || query.Contains("Win32_QuickFixEngineering", StringComparison.Ordinal) ? 2049 : 65;
            var rows = new List<WindowsInventoryRow>();
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    token.ThrowIfCancellationRequested();
                    rows.Add(new(new ReadOnlyDictionary<string, object?>(names.ToDictionary(name => name, name => (object?)item[name]))));
                }
                if (rows.Count >= maxRows) break;
            }
            return rows;
        }, token);

    public Task<IReadOnlyDictionary<string, object?>> ReadRegistryAsync(string subKey, IReadOnlyList<string> names, CancellationToken token) =>
        Task.Run<IReadOnlyDictionary<string, object?>>(() =>
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            token.ThrowIfCancellationRequested();
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(subKey, writable: false);
            return key is null ? new Dictionary<string, object?>()
                : names.ToDictionary(name => name, name => key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
        }, token);
}
