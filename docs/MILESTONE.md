# 里程碑 v0.1 — Windows 验证工程

## 已交付

- Windows x64 可执行程序 remote-hub.exe（Go 标准库，无第三方 Go 模块）。
- Go 领域模型、应用服务、HTTP adapter、组装入口；浏览器界面和 WebRTC 媒体适配。
- 设备临时登记、归属组、设备列表、独立短期令牌、单会话限制和显式只读授权。
- 会话状态/超时/拒绝/撤销、Offer/Answer 顺序及重复信令拦截；默认回环地址。
- 不含系统级输入、后台常驻、远程命令执行、文件或剪贴板权限。

## 2026-12-29 验证结果（用户 Windows 电脑）

| 验证 | 结果 |
|---|---|
| go test -v ./... | 5 个 Go 测试函数 PASS |
| go vet ./... | PASS |
| node --check web/app.js | PASS |
| go build -o remote-hub.exe ./cmd/remote-hub | PASS |
| python tests/smoke.py | 17 个检查 PASS；实际 Windows exe 回环 HTTP，SDP 为测试数据 |
| python tests/media_browser.py | 4 个检查 PASS；两个独立 Edge 浏览器上下文，实际 WebRTC 编码/传输/解码生成的动画画布；同意之前无采集，结束后释放轨道，观看端隐藏，未发现未捕获 JS 异常 |

媒体测试只使用合成画布，没有采集真实桌面。尚未验证不同物理设备、真实系统选择器、跨外网、VPN、TURN、Windows 普通桌面键鼠，也未验证移动系统。这些不是已完成的支持能力。

## 下一阶段验收

1. 在两台真实 Windows 设备上完成 HTTPS 可信测试网络下的显式用户屏幕共享。
2. 建立长期设备身份与公钥验证、会话信令绑定；引入目标端明确授权和本地强制终止的原生 Windows 适配器。
3. 单独验证 Windows 输入能力、窗口/显示器边界、权限撤销、本地优先与资源清理；不能越过系统安全桌面。
4. 以标准 WebRTC 实现协商与可配置短期 TURN 凭证，验证 LAN/VPN/公网候选与回退。
5. 按总体设计逐步接入 Flutter/Rust 和其他 OS 适配器；在未经真实设备验证前不承诺平台支持。

架构阶段性取舍：本机已有 Go 和 Edge，尚未发现 Flutter/Rust 工具链。先实现可验证的协议/领域底座，而不是四端空壳；后续共享核心按目标架构迁移，版本化 Go API 保持向后兼容。此版本不可用于生产、不应暴露公网。

## v0.1.1 launcher correction
- Direct process startup and local HTTP 200 verified; added readiness-gated browser opening, visible status/error dialogs, and a double-click .cmd fallback. Go tests, vet, build, and 17 smoke checks passed. Chrome app page opened and verified on the user's desktop. No new external listening or capture capability.

## v0.2 native desktop client
Native WinForms main window and session window, with isolated local WebView2 media engine only. Compiled RemoteLink.exe, 8 native checks passed (synthetic video actual WebRTC), native main UI online state and offscreen UI render verified. The external-browser prototype is retained for development only. No system input or WAN claims.

## v0.3 UI redesign
Official design research in desktop/UI-DESIGN-v0.3.md. New original native visual system, adaptive layout, real device search and ID selection, independent media toolbar. Old dist preserved. 8 native UI checks + 8 synthetic-media checks passed. Start desktop/dist-v0.3/RemoteLink.exe via top-level desktop launcher.

## v0.3.1 high-DPI hotfix
Cause verified: v0.3 process DPI awareness=0 (unaware); test monitors at 175% and 100%. Windows bitmap-stretched the old UI. Declared .NET Framework 4.8, Windows 10/11 compatibility, enabled PerMonitorV2 via app config; native AutoScaleMode.Dpi, DPI-aware custom icon, list and font rendering, responsive relayout when moving across monitors. Actual test window on 175% returns 168 DPI / DeviceDpi 168 / PMv2 true, 2152x1338; after moving to 100% returns 96 DPI / DeviceDpi 96 / PMv2 true, 1230x765. Native render inspected at both scales. Eight synthetic-media regression checks passed. The Windows display settings were not changed. Source: https://learn.microsoft.com/en-us/dotnet/desktop/winforms/high-dpi-support-in-windows-forms

## v0.3.2 native paint hotfix
Reported screenshot confirmed black rectangular corners and triangular rendering remnants on custom buttons. Root cause: transparent WinForms double-buffered child buttons painted rounded fills without first fully initializing the background, leaving pixels dependent on native background state. SoftButton now opaque and explicitly paints the correct parent backdrop on every paint. Hero uses its exact vector gradient in the translated child coordinate space, and other custom cards/status/step surfaces explicitly initialize their backdrop. Old v0.3.1 black-seeded paint probe reproduced 80/80 uncleared corner failures; v0.3.2 passed 80/80 normal/hover/pressed/disabled states for 10 buttons across 168/96 DPI. Both native renders inspected, 8 media regression checks passed.
