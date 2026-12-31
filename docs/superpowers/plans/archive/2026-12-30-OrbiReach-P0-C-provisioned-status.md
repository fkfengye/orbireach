# OrbiReach P0-C：可重复部署的证书身份状态服务（08）

## 本轮目标与边界

将临时 CA / 临时 ledger 自检与长期身份服务启动分离，提供独立的本机前台运行入口。此版本只支持 **TLS 1.3 双向认证、连接状态确认与断连**（C/O、Q/P），不提供设备列表、配对、屏幕共享、输入、文件、远程命令，也不监听 LAN/WAN。原有桌面预览和自检保持原状，两种服务模式不可混用。不得把本轮视为实际双设备远控成功。

## 部署目录（由操作者自己准备）

建议将以下目录置于源码仓库和 Windows 发布包之外，设置当前操作者与服务账户的文件访问权限。服务需要自己的 TLS 叶证书私钥，**绝不需要 CA 签名私钥**。不导入系统根证书，不自动生成根，不调用外部签发接口。

| 文件 | 用途 |
| --- | --- |
| deployment.local.json | 明确指定服务名称、监听地址和两个 CA 根证书的完整 SHA-256 |
| server-root.der | 服务端身份的自签 CA 公共 DER |
| client-root.der | 设备证书签发的独立自签 CA 公共 DER，必须使用不同密钥 |
| server-cert.pem | 由 server-root 直接签发的单张叶证书，包含匹配 SAN、digitalSignature 和 serverAuth |
| server-key.pem | 与服务端叶证书对应的 PEM 私钥（操作者管理，严禁提交） |
| state/ | 显式 init 生成：绑定指纹、V2 身份目录、证书准入/撤销记录 |

配置模板见 `docs/superpowers/examples/identity-deployment.example.json`。模板中的零值不是证书指纹，必须替换成独立确认的真实公共 DER SHA-256；服务名称使用证书 SAN，路由与服务名称独立。仅接受数字 loopback 地址（IPv4/IPv6），端口 0 用于测试。根证书必须当前有效，且服务根与设备根不仅 DER 不同，公钥也必须不同。

设备证书应由操作者在离线审批后使用 **client CA** 签发，符合现有 P-256、clientAuth、digitalSignature、最长 24 小时和无 SAN 策略。先经可信独立渠道比较证书完整摘要及设备公钥完整指纹，再登记公共 DER。现有实验签发生成的是临时实验 CA 证书，不能用作此部署的可信证书。

## 命令（相同 remote-hub.exe，互斥启动模式）

以下示例中 `<...>` 是必须替换的占位符，命令在操作者准备的隔离目录执行。初始化不会覆盖或修复已有状态；检查需要已有完整状态。初始化、登记、撤销和检查会在配置目录内使用排他锁；服务运行时必须停止服务再操作。

```powershell
.\remote-hub.exe -identity-config "<配置文件>" -identity-action init
.\remote-hub.exe -identity-config "<配置文件>" -identity-action check
.\remote-hub.exe -identity-config "<配置文件>" -identity-action admit -identity-cert "<设备证书 DER>" -identity-digest "<完整证书 SHA256>" -identity-fingerprint "<完整 SPKI SHA256>"
.\remote-hub.exe -identity-config "<配置文件>" -identity-action serve
# 前台 Ctrl+C 停止服务并结束活动连接
.\remote-hub.exe -identity-config "<配置文件>" -identity-action revoke -identity-digest "<完整证书 SHA256>"
```

服务器只监听本机，最多 16 个并发连接，空闲 5 秒断开，每条连接仍受证书和登录租约限制；服务证书/根到期自动退出。未登记、撤销、过期、错根和错名均不能得到状态确认。登记不是登录，必须在同一条 TLS 连接证明私钥持有。运行时只读准入 ledger，不加载签发 CA 密钥，不提供登记和签发网络入口。撤销使用原持久 tombstone，不能通过重复登记恢复旧证书。配置绑定根指纹和服务名称，不能将旧状态直接迁移到另一个信任域。

## 故障与恢复

- 无配置或配置错误：不启动，不回退到临时预览。
- state 不存在：仅允许明确 init；缺文件、版本错误、绑定不符、未完成撤销：拒绝，不能自动重置。
- .deployment.lock 已存在：说明另一个协作实例正在使用，或进程异常终止。不得自动抢锁；先确认实例全部退出、备份并核查状态，再由操作者恢复。该开发版文件方案不防拥有本地写权限的恶意进程、文件回滚或电源故障，不可作为多进程事务数据库。
- 新模式是强制双向 TLS，不允许无证书的预检走普通 HTTP 或旧群组路径。原有 GUI 的实验认证仍使用临时身份；持久部署的 Windows 实际身份登录尚未接入 UI。

## 验收

`cmd/remote-hub/identity_deployment_test.go` 使用临时独立根、测试软件 P-256 密钥、隔离文件和真实 loopback TCP：未知证书拒绝，正确指纹离线登记，标准 TLS 1.3 连接通过，关闭并重新加载部署和身份目录后仍可连接，撤销后拒绝且不能恢复，缺失状态及非法配置拒绝、不允许第二写者。包内 `remote-hub.exe` 通过可选环境变量 `ORBIREACH_DEPLOYMENT_EXE` 进行真实 CLI 回归。该测试不涉及用户真实 CNG 密钥和私钥。

后续里程碑：持久服务配置与原生客户端的明确身份登录入口对接，然后实现经过双端同意的实际设备配对，并安排两台经授权的物理设备测试。
