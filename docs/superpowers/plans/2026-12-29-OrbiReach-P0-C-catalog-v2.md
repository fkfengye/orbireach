# OrbiReach P0-C 第四轮：身份目录 V2 与兼容迁移

日期：2026-12-29

分支：`feature/art_base_20261229_v2`

基线：`9daf2fe`

## 1. 本轮目标

让上一轮 Windows CNG 的 P-256 公钥身份与 V1 的 Ed25519 公共元数据在同一目录模型中兼容；避免因升级、错误输入、文件占用或意外恢复旧备份使已撤销的信任重新生效。

本轮仍是应用层/存储层改造。没有将目录注册到现有 HTTP Hub，没有读取、迁移用户真实配置或生成用户私钥，也没有新增设备登录、远程控制、自动配对或网络监听能力。

## 2. V2 模型及兼容规则

| 项目 | V1 | V2 |
|---|---|---|
| 版本 | 1 | 2 |
| 公钥格式 | 原 32 字节旧公钥元数据 | 明确算法字段 `Ed25519-Raw-v1` 或 `ECDSA-P256-SPKI-v1` |
| ID | SHA-256(旧公钥) | 旧 ID 保持不变；P-256 使用规范 SPKI 的 SHA-256 |
| 相同显示名 | 不作为认证标识 | 不继承其他密钥的身份、信任或已授权会话 |
| 关系记录 | 双方 ID、批准时间、可选撤销时间 | 保留全部记录和时间，不凭新算法自动创建信任 |
| 读取/写入 | 仅作为升级来源 | 仅允许保存 V2；严格字段检查 |

V1 的 32 字节数据是公共元数据，不意味着实际 Ed25519 私钥持有证明已通过。V2 新增的 P-256 数据也只是公钥与指纹。真实身份登记仍由未来经过审核的认证适配器完成，不能将公钥、ID、显示名或临时组密钥当作认证凭据。

## 3. 分层与迁移流程

```text
[IdentityRegistry.Open]
  └─ IdentityStore.Load
     └─ strict JSON + schema + domain validation
  └─ MigrateIdentitySnapshot (pure domain)
     ├─ clone V1 -> V2
     ├─ tag legacy algorithm
     └─ preserve identity IDs / approval / revocation
  └─ IdentityStore.Save
     ├─ compare candidate with exact migrated snapshot
     ├─ write + sync same-directory temporary V2 file
     ├─ exclusively create .v1-backup with original bytes
     ├─ replace primary
     └─ reread and compare new catalog
  └─ Open returns registry only after successful migration
```

单一写入者是当前开发文件适配器的前提。原始 V1 字节保留为 `<目录文件>.v1-backup`，备份也作为迁移标记，绝不作为可用身份目录回退读入。旧主文件与备份同时存在、主文件丢失但备份仍存在、主文件损坏、未知版本时均拒绝打开；不删除标记、不重置数据、不自动重新授予旧信任。恢复应使用经人工审阅的可靠最新状态，而不是直接把旧备份恢复成授权状态。

Go 官方说明非 Unix 平台的 `os.Rename` 不保证原子性。因此当前实现通过独占备份、完整写入、回读比对与失败关闭降低升级风险，**不宣称具备断电事务或对任意本地文件篡改的抵抗能力**。普通撤销保存失败后的跨进程持久恢复问题仍需事务存储设计；当前仓储仅保证发现故障时在进程内关闭信任，不能把未完成的写入视为已持久撤销。

参考：[Go os.Rename](https://pkg.go.dev/os#Rename)、[Windows CreateFileW 文件共享规则](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew)。

## 4. 实际完成与验证

| 验证内容 | 结果 |
|---|---|
| 常规 Go 回归 | 32 个顶层测试重复三次通过；另 2 个需实际 CNG 公钥的可选测试单独通过；go vet 通过 |
| V1 迁移 | 原 ID、名字、创建时间、已批准关系与撤销时间保持；迁移不可修改旧数据副本 |
| V2 算法与严格 JSON | P-256 与 Ed25519 双格式，错误算法、错误 ID/编码、重复字段、大小写歧义、缺失/null 容器、显式 null 撤销、混合版本及未知版本全部拒绝 |
| 真实 Windows 文件占用 | 用仅允许读写、不允许删除/重命名的文件共享句柄锁住临时 V1 文件；迁移失败，主文件和备份原始字节保留，随后打开拒绝 |
| 意外降级及恢复 | 阻止 V1 覆盖、旧备份恢复、丢失主文件后回退及损坏文件覆盖 |
| 授权边界 | 仅迁移数据不能认证临时登录；新 P-256 同名设备不继承旧信任；配对后每次会话仍需独立同意 |
| CNG / 界面回归 | 13 个本机密钥测试，3 项公钥验证与 V2 往返测试，8 项身份窗口测试通过；测试私钥均已清理 |
| 旧客户端兼容 | HTTP 17/17、Windows 原生 WebRTC 合成视频 8/8；未捕获真实屏幕 |

## 5. 构建与试用

为避免覆盖当前正在使用的开发客户端，在单独目录构建 V2：

```powershell
powershell -NoProfile -File .\desktop\build-v0.4.0-dev.ps1 -OutputName dist-v0.4.0-dev-v2
powershell -NoProfile -File .\desktop\test-local-identity.ps1
```

运行 `desktop/dist-v0.4.0-dev-v2/RemoteLink.exe`。旧 `dist-v0.4.0-dev` 可执行文件及运行进程保留；原 v0.3.2 稳定启动器不变。界面沿用上一轮的「本机身份」，该入口仍只管理用户主动创建的本地 Windows 密钥，目录 V2 还没有正式客户端远端配对功能。

## 6. P0-C 余项

1. 对标准认证适配器、证书生命周期、可信本地批准和真实系统密钥保护做独立安全审查，保证不将指纹抵充凭据。
2. 验证真实不同 OS 用户与设备之间的身份隔离；规划显式撤销/删除与事务级可恢复存储，完成故障恢复测试。
3. 在隔离的双设备环境验证用户可见的设备绑定与当前会话明确同意、拒绝、停止及撤销；未验证前不得宣称正式可信配对或跨设备远程访问。
