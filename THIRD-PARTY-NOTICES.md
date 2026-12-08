# Third-Party Notices

LEGDBComparer is licensed under Apache License 2.0 (see [LICENSE](LICENSE)).
It depends on the NuGet packages below. Versions are the ones resolved at the
time of writing; check `dotnet list package --include-transitive` for current ones.
All licenses are compatible with Apache 2.0 and allow redistribution in binary form.
Binary distributions of this app MUST ship this file together with `LICENSE` and `NOTICE`.

## Direct dependencies

| Package | Version | License | Copyright |
|---|---|---|---|
| Avalonia | 12.2.1 | MIT | The AvaloniaUI Project |
| Avalonia.Desktop | 12.2.1 | MIT | The AvaloniaUI Project |
| Avalonia.Themes.Fluent2 | 12.2.1 | MIT | The AvaloniaUI Project |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | .NET Foundation and Contributors |
| Microsoft.AspNetCore.DataProtection | 10.0.x | MIT | Microsoft Corporation |
| Microsoft.Data.SqlClient | 8.0.0 | MIT | Microsoft Corporation |
| Microsoft.Extensions.DependencyInjection | 10.0.x | MIT | Microsoft Corporation |

## Transitive dependencies

MIT license:

- Avalonia.BuildServices, Avalonia.FreeDesktop, Avalonia.FreeDesktop.AtSpi, Avalonia.HarfBuzz,
  Avalonia.Native, Avalonia.Remote.Protocol, Avalonia.Skia, Avalonia.Win32, Avalonia.X11
  (Copyright The AvaloniaUI Project)
- HarfBuzzSharp and HarfBuzzSharp.NativeAssets.{Linux,macOS,WebAssembly,Win32};
  SkiaSharp and SkiaSharp.NativeAssets.{Linux,macOS,WebAssembly,Win32}
  (Copyright Microsoft Corporation)
- MicroCom.Runtime (Copyright 2021 Nikita Tsukanov)
- Tmds.DBus.Protocol (Copyright Tom Deseyn)
- Microsoft.AspNetCore.Cryptography.Internal, Microsoft.AspNetCore.DataProtection.Abstractions,
  Microsoft.Bcl.Cryptography, Microsoft.Data.SqlClient.Extensions.Abstractions,
  Microsoft.Data.SqlClient.Internal.Logging, Microsoft.SqlServer.Server,
  Microsoft.Extensions.{Caching.Abstractions, Caching.Memory, Configuration.Abstractions,
  DependencyInjection.Abstractions, Diagnostics.Abstractions, FileProviders.Abstractions,
  Hosting.Abstractions, Logging.Abstractions, Options, Primitives},
  System.Configuration.ConfigurationManager, System.Diagnostics.EventLog,
  System.Security.Cryptography.{Pkcs, ProtectedData, Xml}, System.Threading.RateLimiting
  (Copyright Microsoft Corporation)

Other licenses:

- **Avalonia.Angle.Windows.Natives** (Windows only): BSD 3-Clause, Copyright 2018 The ANGLE Project Authors.
  Full text ships in the package's `LICENSE` file.
- **Microsoft.Data.SqlClient.SNI.runtime** (Windows only): Microsoft Software License Terms
  (Distributable Code). Redistribution of the object code is allowed with the conditions in the
  package's `LICENSE.txt` (e.g. no use of Microsoft's names to promote the product, license terms
  of your app must protect the code at least as much as these terms).

## MIT License text

```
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
