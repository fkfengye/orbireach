# OrbiReach Monorepo 回归验收（2026-12-30）

## 验收范围
- 分支：`feature/art_base_20261230_v2`；基线提交 `41932a6`，包含本地未提交的 Monorepo 重构。
- 仅验证既有功能，不扩展功能，不修改业务代码，不连接实际手机、外部网络或采集用户屏幕。
- 独立生成 Windows 27 / Android 28，保留历史构建。

## 本次实测

| 检查项 | 结果 |
|---|---|
| Go 全量测试（`go -C server/signaling-server test -count=1 ./...`） | 11 个有测试的包通过，2 个包无测试文件 |
| Go vet | 通过 |
| Rust workspace / fmt / clippy | 7 crate 编译、13 个单元测试通过，Clippy 零警告 |
| 中文路径空缓存 Rust 冷编译、Windows C# P/Invoke | 7 crate 编译通过、10 项设备码 ABI 对照通过 |
| 构建编号与打包清单 | 9 项编号规则、2 项清单回归通过，ZIP 14 个运行文件及清单 |
| 目录命令契约 | 54 项通过 |
| 原生身份、公开 CSR、证书检查、授权 | 本地身份脚本全部通过，包括显式签发与拒绝、过期、回滚拒绝 |
| TLS / 服务信任 / 状态诊断 | 双向 TLS 真实环回及 9 类拒绝测试、8 项信任检查、6 项诊断通过 |
| 打包 CLI 与 HTTP | 2 项 CLI、18 项 HTTP 检查通过 |
| 原生登录与设备配对 | 21 项通过 |
| 原生授权观看 | 8 项通过（合成视频） |
| 会话关闭保护 | 24 项时限/状态与 13 项合成媒体安全检查通过 |
| Windows UI | 46 项布局记录与 22 项像素哈希与基线完全一致 |
| Android JVM | 默认 TLS、Conscrypt 两套互操作与目录、取消、诊断通过 |
| Android APK | 构建与 v2/v3 debug 签名验证成功；四种 ABI |

所有正式回归脚本返回 0。冷编译手动探针首次使用相对路径时 C# 编译器无法解析源文件，按项目既有脚本改用绝对路径后成功；非产品代码缺陷。

## 构建产物
- `artifacts/windows/x64/dist-v6.12.30.27-dev-regression/RemoteLink.exe`
- `releases/windows/x64/dist-v6.12.30.27-dev-regression.zip`，SHA-256：`78fc6cacdb37485ddb1ab1d6d48f0816300999b53ec7c55e6c98075942e9372e`
- `releases/android/universal/dist-v6.12.30.28-dev-regression.apk`，SHA-256：`c2b8c7016d204029ff8ab1b1d84e03830dee779e38e6879c43fed862b35a593e`
- 独立冷编译的 Rust DLL SHA-256：`66688e5acd31041ef616e85833891e4427bccac91d7ceae7e7f2ff7bb6170000`；复制到隔离探针目录后校验哈希一致。实际 Windows/Android 产品包尚未接入 Rust 核心，不将 ABI 探针通过视为生产集成通过。

## 尚无验收结论的范围
真实双设备 LAN/VPN/跨外网连接、真实屏幕采集、键鼠/触控注入、硬编解码、公网 P2P/TURN、iOS/macOS/Linux 客户端、独立 API/Relay 服务，均未通过本次真机端到端验收（部分仅有边界定义或尚未实现）。Android APK 已构建，未重新安装到手机测试。代码质量审计仍有 170 条超过 160 字符的行、20 个疑似忽略异常位置；这是启发式指标，不能视为所有编码规范均已达标。

## 下一步
在继续功能开发之前，优先保证共享 Rust 协议/会话规则与生产客户端行为一致、逐步接入正式 FFI 与构建链，然后继续模块拆分和代码质量治理。未提交、未推送。
