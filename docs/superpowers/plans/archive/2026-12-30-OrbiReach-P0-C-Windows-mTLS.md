# OrbiReach P0-C：Windows CNG 双向 TLS 身份适配与验证

日期：2026-12-30（北京时间）。承接 `5f9e62d`。本次为身份认证组件的独立开发验收，不是正式网络发布。

## 1. 本轮交付与分层

| 层 | 代码 | 职责 |
| --- | --- | --- |
| Windows 平台身份 | `desktop/src/LocalIdentity.cs` | 使用已有用户级 CNG 签名密钥，将匹配的公开 DER 证书绑定到该密钥。限制输入大小和类型；拒绝错误指纹、错误密钥、非公开 DER。无需导出私钥，不向 Windows 证书存储写入。 |
| Go TLS 适配层 | `internal/adapters/identitytls/client_identity.go` | 从真实完成的服务端握手状态提取 P-256 公钥；显式信任根再次校验证书链、有效期、签名用途及客户端认证用途；拒绝未验证、恢复的握手及过时协议。返回不可直接修改的公开身份信息。 |
| 应用层 | `internal/application` | 维持临时登录、双向配对、单次观看同意、停止会话相互独立。TLS 证明不自动授予信任或观看权限。 |
| 测试层 | `desktop/tests/WindowsTlsProbe.cs`、`internal/application/windows_cng_tls_test.go` | Windows .NET Framework 4.8 SslStream 与 Go TLS 在 127.0.0.1 临时回环端口实际互操作；仅交互一次测试确认字节。证书签发使用测试进程内的临时 CA。 |

链路：一次性 CNG 密钥 → 标准 CSR → 测试 CA 签发客户端证书 → CNG 私钥绑定 → SslStream/Go mTLS → 经过双方验证的测试确认 → 公共身份适配器 → 独立应用层门禁。

重要区别：CSR 的签名只能证明申请形成时持有私钥，不能作为登录凭证；证书绑定也不是证书信任判断。应用层接收通过真实 TLS 状态提取的公开身份，配对及会话投票仍然是合成测试。生产 Hub 仍使用原有回环预览，没有新增认证或远控网络路由。

## 2. 测试结果

执行 `powershell -NoProfile -File .\desktop\test-windows-tls.ps1`。

| 场景 | 实际结果 |
| --- | --- |
| 两个独立一次性 Windows CNG 签名密钥 | 两次真实 TLS 1.2 双向握手成功；Go 所见指纹与各自 CSR 一致。每次从测试进程清理密钥。 |
| 无客户端证书、未知签发者、过期证书、错误认证用途 | Go 实际拒绝握手；并非以超时充当拒绝证据。 |
| 错误私钥、非证书编码、错误显示指纹 | Windows 在绑定阶段明确拒绝，未建立连接。 |
| 错误服务端固定证书、错误服务端名称 | Windows 认证明确失败、未发送测试确认字节。 |
| TLS 适配器异常状态 | 拒绝未完成、恢复、未验证、低于 TLS 1.2、缺失叶证书的状态；拒绝不相关信任根及已过期状态。 |
| 应用层 | 未配对、单方配对投票不能观看；双向配对后仍需被控端单次授权；结束后信令被拒绝。此项是状态机验收，不是远程画面验收。 |

### 关键发现

在现有 Windows/.NET Framework 4.8 SChannel 实测中，服务端可能在 Windows 客户端拒绝其证书之前已经验证客户端证书（错误固定证书及错误名称两项都观察到该现象）。测试要求客户端成功认证后发出确认字节，服务端才能继续测试；这个字节不是新认证机制，也不能证明恶意客户端遵循策略。TLS 1.2 客户端证书身份可能已暴露给未认证服务端，因此正式方案必须进一步验证受信任服务端的预先校验和 TLS 版本/隐私策略。生产不复用测试固定证书回调，不安装测试 CA，不直接把该测试结果推断为公网可用。Go 内存 TLS 1.3 测试此前已通过，但不是 Windows TLS 1.3 实机结果。

下一步正式接入的必要条件：受控签发、明确可信根的分发和轮换、证书撤销/有效期与在线登录寿命绑定、断开即注销、连接级身份绑定、持续信任和逐次同意。任何失败禁止回退到匿名或临时组授权。真实身份端口与旧预览必须隔离。无真实设备访问许可不测试其他设备。

### 回归及构建

- 常规 Go 顶层测试 37 项，连续运行三轮通过；`go vet ./...` 通过。
- 原生 CNG 密钥 15 项检查、跨语言互操作 3 项、身份与配对 UI 21 项检查通过（本机 DPI 168）。
- HTTP 冒烟 17 项及真实 WebRTC 合成媒体 8 项通过，无实际用户屏幕采集。
- 独立构建 `desktop/dist-v0.4.0-dev-authlab/RemoteLink.exe` 成功，原 `dist-v0.4.0-dev` 用户进程仍运行。

## 3. 真机验收卡（当前阻塞，不能计为已通过）

### 现阶段可复现（单 Windows 主机）

1. 运行上述 TLS 测试脚本，确认九类拒绝与两次成功握手，所有探针输出 CLEAN。
2. 运行 `desktop\dist-v0.4.0-dev-authlab\RemoteLink.exe`，整个目录必须保留。此构建仍为原有临时组预览；本机身份与证书请求 UI 可用，但未公开真实认证入口。
3. 运行原生合成媒体自测及 HTTP 冒烟自测，不涉及用户显示内容。

### 完成正式安全接入后才执行（两个不同物理 Windows 系统）

前置：独立设备 A/B、明确本人授权、被控端可现场交互、两端实际独立身份、可信局域网及已审计的只读认证构建；不暴露公网、不使用真实私密画面。选择一张无敏感内容的测试窗口。

| 验收 | 预期 | 状态 |
| --- | --- | --- |
| 首次启动 | A/B 指纹不同；复制程序不会复制私钥 | 待真机 |
| 不配对/单方确认/拒绝/过期 | 无法建立观看会话 | 待真机 |
| 双方明确确认完整指纹 | 配对成立但不自动分享画面 | 待真机 |
| 逐次请求与同意 | 被控端明确同意且选择测试窗口后才显示 | 待真机 |
| 停止/关闭/网络断开/撤销 | 立即停止，旧请求及连接不自动恢复 | 待真机 |
| 重启与证书过期/撤销 | 不恢复历史会话；不合格身份无法登录 | 待真机 |

记录每步的构建哈希、设备数量/独立 Windows 用户、是否通过及失败原因。两个同主机测试进程不能替代两个真实物理设备。目前只有一台连接的 Windows 主机且正式客户端认证接口未接入，真机验收仍阻塞。

兼容性记录（每台设备独立填写）：构建/提交、Windows edition/build/UBR、.NET 版本、实际传输提供者、配置 TLS 下限与实测协商版本，以及连接是回环还是两个物理系统。当前实验采用 SslStream/Schannel 与 Go crypto/tls，显式配置 TLS 1.2，实际协商 TLS 1.2；不能据此声称 Windows 已验证 TLS 1.3。详见[登录生命周期验证](../../specs/2026-12-30-OrbiReach-P0-C-login-lifecycle.md)。

追加真机测试（待正式认证与媒体接入，均未通过）：

- 接近到期：被控端登录已经持续 14 分 50 秒，申请查看。客户端应明确提示仅剩约 10 秒或要求重新认证，不应以泛化连接错误结束；实际共享在到期自动停止。重新认证只能保留有效配对，不能恢复旧的观看授权。
- 静默信令失联：授权测试窗口正在共享时，信令不经正常关闭而失联，媒体可能仍具备路径。分别记录服务发现失联、被控端停止采集、观看端停止播放时间；验证被控端本地停止始终有效，信令恢复不能重启已失效授权。

[本机会话授权预算与受控失联验证](2026-12-30-OrbiReach-P0-C-session-watchdog.md)：上述两类情景已补充同一台 Windows 主机的确定性与合成 WebRTC 测试，真机实际屏幕仍待验收。

## 4. 参考

- [Microsoft .NET Framework SslStream AuthenticateAsClient](https://learn.microsoft.com/en-us/dotnet/api/system.net.security.sslstream.authenticateasclient?view=netframework-4.8)
- [Microsoft ECDsaCertificateExtensions.CopyWithPrivateKey](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.x509certificates.ecdsacertificateextensions.copywithprivatekey?view=netframework-4.8)
- [Microsoft certificate selection and validation](https://learn.microsoft.com/en-us/dotnet/framework/network-programming/certificate-selection-and-validation)
