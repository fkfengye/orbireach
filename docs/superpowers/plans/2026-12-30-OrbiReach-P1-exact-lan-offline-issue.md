# P1 真机联机准备：版本 3 精确来源与离线公开申请签发

2026-12-30，实施依据：`2026-12-30-OrbiReach-P1-mobile-device-integration-and-code-quality.md`。本次只实现离线工具与精确网络范围，不启动用户真实网络服务，不自动调整 Windows 防火墙或驱动。

## 变更

- `deploymentConfig.version=3`：必须指定单一私有 IPv4 监听地址及 `allowedPeers`（经批准的完整私有 IPv4 地址，1～24 项，必须含本机，不能重复或使用 CIDR）。不允许同时提供 `allowedNetwork`。所有来源在 TLS 握手前按精确集合检查。v1 回环配置、v2 私网 CIDR 配置继续兼容且不能混用新字段。
- `remote-hub -identity-action issue` 独立离线流程：必须传入公开的 CSR、经独立校验的完整申请 SHA-256 和公钥指纹、部署目录外经管理员保护的 P-256 PKCS#8 PEM 签发私钥路径及不存在的公开 DER 输出路径。签发器必须与已配置的客户端根完全匹配。复用已有一次性批准及持久准入策略，输出证书而非私钥。登记或输出失败时不隐式重试、不覆盖文件。
- `serve` 等其他动作拒绝签发专用参数，运行时仅持服务端 TLS 叶证书密钥，不持客户端 CA 签发密钥。公开配置 `profile` 的格式不变，v3 支持导出。

示例 `docs/superpowers/examples/identity-deployment-exact-lan.example.json` 所有 IP 和哈希均为占位值，不能直接启动。实际个人热点网络、IP、根证书及签发目录必须独立确认；真实操作前检查 Windows ACL，不将任何真实密钥写进项目、日志或传输内容。本文不提供自动密钥安装、公开签发或公网部署流程。

## 可重复测试

- `go test -count=1 ./cmd/remote-hub ./internal/adapters/identitytls -run 'Test(ExactLAN|OfflineIdentityIssue|LANScopeBothEndpoints|LANExportMobilePublicProfile|DeploymentRejectsMisconfiguration)'`
- 正确的两端地址、同网段第三方拒绝、错误监听地址、重复/公共地址拒绝、v1/v2 不兼容字段拒绝、未登记设备不能导出公开配置。
- 以一次性 fixture 验证错误 CSR 摘要、错误公钥指纹、部署目录内签发私钥、独立目录中错误签发私钥、证书输出冲突全部拒绝；正确公开申请签发并持久登记。
- 实际打包 EXE 使用仅临时测试目录验证 CLI，`ORBIREACH_DEPLOYMENT_EXE` 指向此构建 `remote-hub.exe` 后重跑 `TestOfflineIdentityIssueRequiresExactApprovalAndSigner`、`TestPackagedIdentityDeploymentCLI`。
- 真机实际 CSR、私有网络与双方登录尚未验证。此步骤不宣称手机已连通。

## 下一阶段提醒

Android 应用升级必须保留已登记的 AndroidKeyStore 别名与公开配置，独立对比安装包标识、安装签名和设备公钥指纹；更新后重新登录应识别同一设备，但不得延续已结束的观看授权。真机验证不采集 IMEI/序列号。后续代码治理需检验此条。

## 16 版实际构建验收（开发包）

- 发现旧 Windows 序号分配器忽略 Android 14、15 版。现已复用现有构建编号模块，由两端使用同一个独占锁，扫描 Windows 版本目录/归档/ZIP 与 Android APK；跨端序号测试 9 项通过。Android 构建脚本语法检查通过，本次未生成新 Android APK。
- 构建 `artifacts/windows/x64/dist-v6.12.30.16-dev-phone-approval/RemoteLink.exe` 与 `releases/windows/x64/dist-v6.12.30.16-dev-phone-approval.zip`。ZIP SHA-256: `ba3fb050e5686c685f518d1e63efbdb07bfa6b8d125983e1f468bea206b276f8`。
- Go 全量、go vet、系统 TLS 与 Conscrypt JVM 互操作、打包 EXE 离线签发与模式隔离均已通过。实际手机 CSR 与受许可网络待用户提供/确认。没有打开真实 LAN 监听或更改防火墙。保留默认启动指向此前版本；未提交、未推送。
