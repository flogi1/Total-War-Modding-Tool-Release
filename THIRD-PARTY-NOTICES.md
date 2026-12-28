# Third-party notices

This product includes the following third-party software.

## ZstdSharp.Port 0.8.8

Source: https://github.com/oleg-st/ZstdSharp

Copyright Oleg Stepanischev 2026

Licensed under the MIT License:

```text
MIT License

Copyright (c) Oleg Stepanischev 2026

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## AvalonEdit 6.3.1.120

Source: https://github.com/icsharpcode/AvalonEdit

Copyright 2000-2025 AlphaSierraPapa for the SharpDevelop Team

Licensed under the MIT License:

```text
MIT License

Copyright (c) 2000-2025 AlphaSierraPapa for the SharpDevelop Team

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## RPFM schemas

Source: https://github.com/Frodo45127/rpfm-schemas

Copyright (c) 2020 Ismael Gutiérrez González

Licensed under the MIT License. The full license text is in `schemas/LICENSE`.

## .NET Runtime 8

The package contains the .NET runtime, so nothing has to be installed. Its exact version is in `TotalWarModTool.runtimeconfig.json`.

Source: https://github.com/dotnet/runtime

Copyright (c) .NET Foundation and Contributors

Licensed under the MIT License, except for the files listed below under "Windows files with their own terms":

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

The runtime itself contains software of others. Their notices are in `Readme\dotnet-third-party-notices.txt`, the unchanged file `THIRD-PARTY-NOTICES.TXT` of the NuGet package `microsoft.netcore.app.runtime.win-x64` 8.0.30.

## Windows Presentation Foundation (.NET Desktop Runtime 8)

The .NET Desktop Runtime contains Windows Presentation Foundation (WPF), which draws the windows of this program, and Windows Forms.

Source: https://github.com/dotnet/wpf, https://github.com/dotnet/winforms and https://github.com/dotnet/windowsdesktop

Copyright (c) .NET Foundation and Contributors

Licensed under the MIT License, except for the files listed below under "Windows files with their own terms":

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

Both contain software of others. Their notices are in `Readme\wpf-third-party-notices.txt` and `Readme\winforms-third-party-notices.txt`, the unchanged files `THIRD-PARTY-NOTICES.TXT` of the repositories https://github.com/dotnet/wpf and https://github.com/dotnet/winforms at the tag `v8.0.30`.

## Windows files with their own terms

Microsoft provides some files of .NET on Windows under other terms than the MIT License. This list follows https://github.com/dotnet/core/blob/main/license-information-windows.md and names the files that are in this package.

.NET Library License, https://dotnet.microsoft.com/dotnet_library_license.htm:

- `coreclr.dll`
- `Microsoft.DiaSymReader.Native.amd64.dll`
- `PresentationNative_cor3.dll`
- `vcruntime140_cor3.dll`
- `wpfgfx_cor3.dll`

Windows SDK License, https://learn.microsoft.com/legal/windows-sdk/license:

- `D3DCompiler_47_cor3.dll`
