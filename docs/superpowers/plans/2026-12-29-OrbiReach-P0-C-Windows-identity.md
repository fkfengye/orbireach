# OrbiReach P0-C 第三轮：Windows 本地身份安全存储

日期：2026-12-29

实现分支：`feature/art_base_20261229_v2`

基线：`ef74af5`

## 1. 本轮目标与边界

在原生 Windows 客户端增加持久、用户主动创建的本机身份，验证 Windows 平台密钥托管及跨语言公钥指纹格式。此功能不替代现有临时设备组 ID，也不授予任何远端操作权限；没有新增网络认证、自动登录、远程输入、无人值守共享或公开监听入口。

## 2. 技术决策（ADR-P0C-01）

| 方案 | 选择与理由 |
|---|---|
| Windows CNG 软件密钥存储提供程序 | 当前 .NET Framework 4.8 原生可调用，按 Windows 用户保存密钥，明确限制为签名用途、禁止导出私钥；不将私钥写到安装包、工作目录或应用配置 |
| ECDSA P-256 | 作为候选跨平台公钥算法，先在 Windows 实测；后续仍须验证 Android / Apple 的实际设备与硬件保护能力 |
| 标准 DER SubjectPublicKeyInfo | 公钥编码包含算法与曲线标识，Go 标准库可解析并检查规范编码；设备公开指纹为规范 DER 的 SHA-256 小写十六进制值 |
| 旧版目录兼容性 | 保持现有 v1 Ed25519 元数据与 ID 不变，不把新指纹伪装成旧设备 ID。未来需版本化算法字段、迁移方案和认证适配器 |
| 平台密钥权限 | 使用用户范围的 Microsoft Software Key Storage Provider；软件托管不是 TPM 硬件证明，不能防止同一 Windows 用户下已获执行权限的恶意程序调用密钥 |

公开指纹标识：`ECDSA-P256-SPKI-v1`。公钥指纹仅用于将来人工比对与可信登记，不证明持有私钥、用户身份或远端授权。

参考：[Windows CNG 密钥创建参数](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.cngkeycreationparameters)，[CNG 用户/机器密钥范围](https://learn.microsoft.com/dotnet/api/System.Security.Cryptography.CngKeyOpenOptions)，[BCRYPT ECC 公钥格式](https://learn.microsoft.com/en-us/windows/win32/api/bcrypt/ns-bcrypt-bcrypt_ecckey_blob)。

## 3. 分层与客户端入口

```text
MainForm · 左侧「本机身份」
      │
      ▼
IdentityDialog（只读状态、显式创建、公开指纹复制）
      │ ILocalIdentityStore（依赖接口）
      ▼
WindowsCngIdentityStore（特定平台适配器）
      │
      ▼
Windows 当前用户 CNG KSP
      └── LocalDeviceIdentity（标准 SPKI 与 SHA-256 指纹）

Go domain.P256PublicFingerprint（仅规范公钥验证）
      └── 独立，不接入旧 v1 目录、HTTP、远程会话
```

- 只读状态检查不创建密钥，首次点击「创建本机身份」后才创建。
- 已存在的合法密钥复用，不设置覆盖标志；不兼容的密钥策略或读取失败会关闭复制/创建入口。
- 用户界面明确展示「已创建 · 未绑定远端设备」，公开指纹可复制，私钥无导出接口。
- 该 Windows 用户下的客户端副本/更新可复用同一身份。换用真实 Windows 用户、真实机器需另外验证；测试独立命名空间不等于独立 OS 用户。
- 生产密钥没有在开发过程中生成；回归测试使用三个随机命名的临时密钥，全部清理。测试公钥样本/截图/日志放于忽略的缓存目录。

## 4. 使用方式

运行 `desktop/dist-v0.4.0-dev/RemoteLink.exe`，进入侧栏「本机身份」，可查看状态或主动创建。

开发构建：`powershell -NoProfile -File .\desktop\build-v0.4.0-dev.ps1`

本地身份回归：`powershell -NoProfile -File .\desktop\test-local-identity.ps1`

旧版 v0.3.2 已构建可执行文件及原启动脚本保持不变。本阶段尚未切换旧版启动入口。

## 5. 验证矩阵

| 验证 | 结果 |
|---|---|
| Windows CNG 本地实测 | 13/13：无副作用读取、SPKI 长度与指纹、同用户新进程重开、复制程序后复用身份、独立测试命名空间、非机器密钥、禁止私钥导出、签名用途、公开密钥验签与篡改拒绝、不兼容策略拒绝、测试密钥清理 |
| Go / Windows 公钥互操作 | 2/2：规范 DER 指纹与无效输入拒绝；实际 CNG 生成的测试公钥与 Go 指纹完全一致 |
| 新身份窗口 | 8/8：无自动创建、主动创建、完整指纹、未绑定状态、168 DPI 控件边界、再次打开、读取失败、创建失败 |
| Go 全量回归 | 21 个常规顶层测试重复三次通过；Go vet 通过；另有 Windows 互操作测试单独通过 |
| 原有 HTTP / Windows 合成视频 | 17/17 和 8/8；无真实屏幕捕获 |
| Windows 主窗口 / 绘制 | 9/9；168 DPI 44 个状态，0 个黑角清理失败 |
| 真实物理用户/手机 | 未测试；不声称跨设备或实际账号认证完成 |

## 6. 下一阶段门槛

1. 明确身份目录 v2 兼容策略；不能静默覆盖或重新分配 v1 已有身份。
2. 验证真实不同 Windows 用户和独立设备的密钥隔离、备份/恢复及用户主动移除身份流程。
3. 对设备可信登记、证书生命周期和独立本地配对批准做安全审查；实际配对必须使用已验证身份，不能将公开指纹当成登录凭证。
4. 保持每次观看请求的被控端独立同意，再开展真实双设备的拒绝、批准、停止与撤销验证。当前仅本机身份功能已接入原生 UI。
