# WebView2 SDK 1.0.2535.41

This folder contains the Microsoft-signed WebView2 Core and WinForms managed assemblies and the x86/x64 native loader. The files were copied from the WebView2 SDK assemblies already installed with Microsoft OfficePLUS on the development machine; their Authenticode signatures were verified as valid and issued to Microsoft Corporation. They are build inputs embedded into `WARNerd.exe`; the native loader is extracted to WARNerd's cache at runtime. They do not replace or install the separate WebView2 Runtime.

For a fresh SDK download and distribution information, consult [Microsoft's WebView2 documentation](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution). Keep the managed assemblies and native loaders on the same SDK version.
