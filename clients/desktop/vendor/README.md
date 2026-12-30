# WebView2 SDK dependency

The desktop build requires Microsoft's official WebView2 SDK, version **1.0.4402.50**.
The package is restored locally and not committed to Git.

Download from https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50 and save the package as
`clients/desktop/vendor/Microsoft.Web.WebView2.1.0.4402.50.nupkg`.

From the repository root, the equivalent restore command is:

```powershell
Invoke-WebRequest -Uri 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/1.0.4402.50/microsoft.web.webview2.1.0.4402.50.nupkg' -OutFile 'clients/desktop/vendor/Microsoft.Web.WebView2.1.0.4402.50.nupkg'
```

The build extracts the required runtime DLLs and the vendor's license/notice files. The WebView2 Runtime itself must already be installed.
