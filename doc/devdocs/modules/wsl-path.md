# WSL Path

Enable **WSL Path** under **File Management** in PowerToys Settings. In File Explorer, right-click a file or folder, choose **Copy as WSL path**, then choose a WSL distribution. Right-clicking empty space in a folder instead copies that folder's path.

| Explorer path | Copied text |
|---|---|
| `C:\Projects\My File.txt` | `/mnt/c/Projects/My File.txt` |
| `\\wsl.localhost\Ubuntu\home\me` | `/home/me` |
| `\\wsl$\Debian` | `/` |

### Distributions and drive mounts

The submenu lists the installed distributions from `HKCU\Software\Microsoft\Windows\CurrentVersion\Lxss`, default distribution first. The list is read each time the menu opens, so it never starts WSL and newly installed distributions appear immediately. Docker Desktop's internal `docker-desktop*` distributions are hidden. If no distribution is installed, the command copies directly using `/mnt`.

When you choose a distribution, drive-letter paths use that distribution's mounts:

- If the distribution is running, the command asks it with `wsl.exe -d <name> --exec wslpath -u X:/`. This honors a custom `automount.root` in `wsl.conf`. A drive the distribution hasn't mounted uses the root found for `C:`.
- If the distribution is stopped, the command assumes the default `/mnt` without starting it. Turn on **Start a stopped distribution to read its drive mounts** to start it and ask instead. Copying can then take several seconds.

Paths inside a WSL share (`\\wsl.localhost\...`) are copied as-is, whichever distribution you choose. If a lookup fails, the clipboard isn't replaced.

The command copies plain text without shell quoting. If you select several supported items, it copies one path per line. Ordinary network shares and virtual Explorer locations without filesystem paths are not supported. An unsupported selection does not replace the clipboard.

## Implementation and verification

The same native Explorer command is registered through a sparse MSIX on Windows 11 and a per-user Explorer verb on Windows 10. The module is off by default. Group Policy can force its enabled state. The runner saves the module's `settings.json` (`start_stopped_distributions`), and the Explorer command reads it on each copy.

- Run the native `WslPath.UnitTests` project for drive, distribution, extended-length, and unsupported-path cases, plus distribution-name validation and `wsl.exe`/`wslpath` output parsing.
- Build `WslPath.FuzzingTest` in `Release|x64` and run the resulting executable with `-runs=10000` for an ASan/libFuzzer smoke run of the production converter.
- In an isolated PowerToys installation on each Windows version, enable WSL Path and check a file, a folder, a multi-selection, and a right-click on the current folder's empty space. Paste into a text editor and compare the exact text. Repeat in a WSL share, verify an ordinary UNC share does not offer the command, and disable the module to verify the command is removed.
