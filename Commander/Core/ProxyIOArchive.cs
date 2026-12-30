using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Commander.CommanderIO;
using Commander.Dtos;
using IOLib;
using ZipLib;

namespace Commander.Core
{
    public partial class ProxyIO
    {
        // F5 out of an archive: extract into a temp folder on the destination volume, then move in with the F5 conflict rules.
        private TransferJob ExtractJob(List<ArchiveEntryStructure> items, string destination, TransferOptions options)
        {
            return new TransferJob("Copying", destination, j =>
            {
                Busy();
                var temp = Path.Combine(destination, ".mmc-unzip-" + Guid.NewGuid().ToString("N"));
                try
                {
                    // shortcut: the total is not known up front, so the bar follows the current file; sum the entry sizes if that is not enough.
                    int index = 0;
                    string current = null;
                    var links = ArchiveReader.Extract(items[0].ArchiveFile, items.Select(i => i.Item).ToList(), temp, (name, written, size) =>
                    {
                        j.Pause.Wait(j.Token);
                        j.Token.ThrowIfCancellationRequested();
                        if (name != current)
                        {
                            current = name;
                            index++;
                        }
                        j.Report(new TransferProgress { FileIndex = index, FileCount = index, CurrentName = name, FileBytes = written, FileTotal = size, Bytes = written, TotalBytes = size });
                    });
                    foreach (var link in links)
                        _ioManager.LogError(string.Format("Skipped link {0}", link));
                    var engine = new TransferEngine(options, c => _dialogs.AskConflict(c).GetAwaiter().GetResult(), j, j.Pause, j.Token);
                    var sources = Directory.GetFileSystemEntries(temp);
                    // A move renames whole folders, which would pass by the filter.
                    var result = options.Include == null ? engine.Move(sources, destination) : engine.Copy(sources, destination);
                    foreach (var error in result.Errors)
                    {
                        j.AddError();
                        _ioManager.LogError("Cannot copy " + error);
                    }
                    if (result.Cancelled)
                        _ioManager.LogInfo("Copying cancelled.");
                    else
                        LogSummary("copied", result.Copied + result.Errors.Count, result.Errors.Count);
                }
                catch (OperationCanceledException)
                {
                    _ioManager.LogInfo("Copying cancelled.");
                }
                catch (Exception ex) when (ex is ArchivePasswordException or System.Security.Cryptography.CryptographicException or SharpCompress.Common.CryptographicException)
                {
                    j.AddError();
                    _ioManager.LogError("The archive needs a password. Use Unzip (Ctrl+U) on the archive file.");
                }
                catch (Exception ex)
                {
                    j.AddError();
                    _ioManager.LogError(ex, "Cannot copy from the archive: " + ex.Message);
                }
                finally
                {
                    try
                    {
                        if (Directory.Exists(temp))
                            Directory.Delete(temp, true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        _ioManager.LogError(ex, "Cannot remove " + temp);
                    }
                    Avaiable();
                }
            });
        }
    }
}
