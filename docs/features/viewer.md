# File viewer

**F3** shows the file under the cursor in a read-only window inside the app. On a folder, F3 opens the folder with
the default app. **Alt+F3** or **E** opens a file with its default app.

The content picks the mode:

- Images (png, jpg, gif, bmp, webp) fit the window. Very large images are decoded at 4096 px on the long side.
- Text shows as lines. The viewer reads the BOM, else UTF-8, else Latin-1.
- Other files show as hex.

A text file over 20 MB shows only its first 20 MB, and the status bar says so. The **End of file** button shows the
last 20 MB. Hex shows only the first 4 MB. Lines over 10,000 characters are cut on screen.

| Key | Action |
| --- | --- |
| Esc, F3 | Close |
| Alt+Down, Alt+Up | Next or previous file of the folder |
| Ctrl+F (⌘F) | Find. Enter goes to the next match, Shift+Enter to the previous one |
| H | Switch between text and hex |
| F4 | Edit the file |

Find moves to the matching line. In hex it searches the rows as they are shown.
