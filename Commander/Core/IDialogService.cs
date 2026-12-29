using System.Collections.Generic;
using System.Threading.Tasks;
using IOLib;
using Commander.CommanderIO;
using Commander.Dtos;
using ZipLib;

namespace Commander.Core
{
    public enum ExtractType
    {
        Here,
        ToSpecificDir
    }

    public class UnZipRequest
    {
        public ZipParameters Parameters { get; set; }
        public ExtractType ExtractType { get; set; }
    }

    // Every question ProxyIO asks the user. Implementations marshal to the UI thread, so callers may be on any thread.
    public interface IDialogService
    {
        Task<bool> Confirm(string message);

        /// <returns>The entered text, or null when cancelled.</returns>
        Task<string> AskText(string message, string initialText = "");

        /// <returns>Null when cancelled.</returns>
        Task<CopyRequest> AskCopy(CopyDialogModel model);

        // Called from the transfer worker thread; implementations marshal to the UI thread.
        Task<ConflictAnswer> AskConflict(Conflict conflict);

        /// <returns>Null when cancelled.</returns>
        Task<DeleteRequest> AskDelete(DeleteDialogModel model);

        /// <returns>The rows to rename, or null when cancelled.</returns>
        Task<IReadOnlyList<RenameRow>> AskBatchRename(IReadOnlyList<RenameItem> items, IReadOnlyCollection<string> existing);

        // Non-modal progress window for a queued job.
        void ShowProgress(TransferJob job);

        /// <returns>Null when cancelled.</returns>
        Task<ZipParameters> AskZip(string directory);

        /// <returns>Null when cancelled.</returns>
        Task<UnZipRequest> AskUnzip(IMetadataFileStructure archive);

        // A newer release was found (#6). Esc answers Later.
        Task<UpdateAnswer> AskUpdate(UpdateModel model);

        Task<IReadOnlyList<string>> GetClipboardFiles();
        Task SetClipboardFiles(IEnumerable<string> paths);
    }
}
