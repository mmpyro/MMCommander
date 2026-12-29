using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Commander.CommanderIO;

namespace Commander.Core
{
    public interface IProxyIO
    {
        Task CopyFile(IEnumerable<IMetadataFileStructure> files, IMetadataFileStructure destinationDir, IOLib.ConflictPolicy policy = IOLib.ConflictPolicy.Ask);
        Task MoveFile(IEnumerable<IMetadataFileStructure> files, IMetadataFileStructure destinationDir);
        Task PasteFromClipboard(IMetadataFileStructure destinationDir);
        // Paths from a drag and drop (this app or Finder/Explorer): the F5 or F6 dialog for them.
        Task DropFiles(IEnumerable<string> paths, IMetadataFileStructure destinationDir, bool move);
        Task ZipFiles();
        Task UnZipFiles();
        Task DeleteFile(IEnumerable<IMetadataFileStructure> files, bool permanent = false);
        Task CreateFile();
        Task CreateDirectory();
        void Run(IMetadataFileStructure selectedFile);
        void RunAsAdmin(IMetadataFileStructure selectedFile);
        Task RenameFile(IMetadataFileStructure selectedFile);
        Task BatchRename(IEnumerable<IMetadataFileStructure> files);
        IIOManager Manager { set; }
        // An operation holds the shared busy lock.
        bool IsBusy { get; }
    }

    // The part of a panel that ProxyIO uses. Notify, Log*, SetBusyApp and UnsetBusyApp may be called from any thread.
    public interface IIOManager
    {
        string ActualPath { get; }
        ObservableCollection<IMetadataFileStructure> Files { get; }
        IMetadataFileStructure SelectedFile { get; }
        void Notify(string msg);
        void LogDebug(string message);
        void LogInfo(string message);
        void LogError(string message);
        void LogError(Exception ex, string message = null);
        void SetBusyApp();
        void UnsetBusyApp();
        void FilterFiles();
        // Null when the panel has no filter; otherwise true for paths the filter keeps.
        Func<string, bool> FilterPredicate();
    }
}
