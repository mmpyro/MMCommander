# Archives

![Ctrl+Z creates an archive from the marked files](../images/zip.png)

**Ctrl+Z** packs the marked files and folders into an archive. Choose the format, the name and the destination.
For zip, you can also set a password (AES-256). **Ctrl+U** extracts the archive under the cursor.

| Format | Create | Extract |
|---|---|---|
| zip (optionally AES-256) | yes | yes |
| tar, tar.gz, tar.bz2 | yes, without a password | yes |
| 7z, rar, gz | no | yes |

The app does not extract an entry that would land outside the target folder (zip-slip).

## Browse an archive

Press **Enter** on a zip, 7z, rar, tar, tar.gz or tar.bz2 file, or double click it. The panel opens it like a folder.
**F5** copies the marked files and folders to the other panel. Links inside the archive are not created.

Browsing is read-only. You cannot write into an archive. Move, delete, rename, edit, open, search, compare
and the other file commands say "Not available inside an archive". To use them, copy the files out first.

You can browse an encrypted zip if the app can read its file list. To get the files out, use **Ctrl+U** on the archive.

## Split and join

**Tools → Split file…** cuts a large file into parts of a chosen size, and **Join files…** puts them back together.
