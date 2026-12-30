# Search

![Find files with a regular expression](../images/search.png)

Press **Ctrl+F** or **Alt+F7** (also ⌘F on macOS), open **Tools → Search files…**, or type "search" in the
[command palette](palette.md). The search starts in the active panel's folder.

| Field | Meaning |
|---|---|
| Look in | The folder to search. **Browse…** picks another one |
| Name | A file name or a regular expression, for example `.*\.pdf`. It can be empty if you give a text |
| Containing text | Optional. Plain text to find inside files, not a regular expression |
| Match case | Match the text with the same upper and lower case. Off by default |
| Whole name / Contains | Match the whole file name, or any part of it |
| Ignore case | Match names regardless of upper and lower case |
| Include subfolders | Search the whole tree below the folder |

Press **Enter** or **Search**. Results show while the search runs, and the status counts the files checked.
**Stop** ends the search early. Closing the window also stops it.
To open the folder of a result, select the result and press **Go to**. The panel you started from opens that folder.
**Search again** runs the same search again, and **New search** goes back to the fields.

The search skips folders that you cannot read, and it does not enter linked folders (reparse points). Thus a search never stops
halfway.

## Text inside files

With a text, each result also shows the first matching line number and that line.

- Files are read as UTF-8, or as UTF-16 or UTF-32 if they start with a byte order mark.
- Binary files are skipped. A file is binary if its first 8 KB have a zero byte.
- Files that are locked or that you cannot read are skipped. Pipes and devices are not opened.
