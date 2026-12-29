# Panels and tabs

![Two panels with three marked files](../images/main.png)

Each panel has these parts:

- Folder tabs. **Ctrl+T** opens a tab, **Ctrl+W** closes it, and **Ctrl+Tab** goes to the next one. Each tab has
  its own back and forward history (**Alt+Left** / **Alt+Right**). The open tabs come back on the next start.
- A breadcrumb. Click a segment to go to that folder. To type a path, click the empty part or press **Ctrl+L**.
- A [filter](filter.md) box.
- A footer. It shows the folder and file counts, the marked size and the free space.

**Space** or **Insert** marks the file under the cursor, and the footer adds up the marked files. **Ctrl+A** marks
all files, **R** inverts the marks, and **T** marks all files of the same type.

The panel with the blue border is the active panel. The toolbar, the menus and the F-key bar act on it. **Tab**
switches between the panels.

## Automatic refresh

A panel follows its folder. When another program creates, deletes, renames or changes something there, the list
updates by itself. Your marks, cursor, sort order, filter and scroll position stay. The update waits while a file
operation or a drag is running. Subfolders are not watched.

Some network drives send no change events. Press **Ctrl+R** to refresh there. You can turn automatic refresh off in
[Settings](settings.md).

## Batch rename

**Ctrl+F2**, or **File > Batch rename…**, renames the marked files and folders. Without marks it renames the one
under the cursor.

- **Find** and **Replace with** change the name, not the extension. You can use a regular expression (`$1` is the
  first group) and ignore case.
- **Name template** builds the new name. `[N]` is the name after find and replace, `[E]` is the extension, and `[C]`
  is a counter. You set the counter start, step and digits.

The preview shows each old and new name. A name that is empty, invalid or already taken shows the reason, and
**Rename** stays disabled. Swapping names and changing only the letter case both work. If one rename fails, the app
puts the old names back and logs what happened.

## Folder shortcuts

Type a shortcut into the path box: `%temp%`, `%desktop%`, `%documents%`, `%programdata%`, `%pf%`, `%pf86%` or
`%windows%`. **Ctrl+D** adds the current folder to your bookmarks. The Navigation menu has the bookmarks, the
history and a folder tree (**Ctrl+Shift+T**).

## Hidden files

**Ctrl+H** hides or shows the dot files and folders in the active panel. You set the default for both panels in
[Settings](settings.md).
