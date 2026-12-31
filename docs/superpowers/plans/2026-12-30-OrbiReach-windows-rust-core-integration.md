# OrbiReach Rust 生产核心集成：第一阶段（Windows 设备码）

基线：e24d1f4（已通过全回归并推送）。功能冻结，保持九位设备码、配对与观看授权行为不变。

## 范围
1. 先给 `FriendlyDeviceCode.Valid` 增加独立契约用例，要求实际依赖同目录 Rust DLL；无 DLL 时拒绝启动/验证而非回退到旧实现。启动时验证 ABI 版本与边界探针，通用错误提示附诊断编号。
2. C# 保留展示和 ASCII 输入解析，Rust `DeviceCode::from_number` 唯一决定数字值合法性；P/Invoke 使用固定宽度数值返回值，限定程序集目录搜索，不引入指针、密钥、采集或网络能力。
3. 提取 Rust Windows 构建脚本，复用已验证的 UTF-8 源路径与 ASCII 目标路径，锁定依赖、离线构建；Windows Release 包必须包含 DLL。清单 schema 3 固定 15 文件；历史 schema 1/2 仍能验证、归档，不为旧包添加新依赖。
4. 在 Windows 正常启动与 ABI 探针验证 DLL 位置、固定测试向量、缺失 DLL 拒绝，复测目录契约、实际登录/配对、合成视频以及布局/像素与包完整性。Android 同一规则暂保留原实现，后续独立 JNI 工程；本阶段不升级会话授权状态机，不扩展控制功能。
5. 产出全新序号包；不覆盖旧包、不修改默认指针、不部署、不提交推送后续增量。

## 验收判据
Rust fmt/test/Clippy 通过；C# 新增契约测试先红后绿；正式 EXE 装载随包 DLL，缺失或版本错误不允许继续；清单验证 schema 3 要求 DLL、历史兼容；Windows 原生已有用例通过。


## 实施与验收结果（22 点本地时间）

- 已完成 Windows 设备码实际 Rust ABI 调用；正式客户端启动时验证 ABI，错误只显示通用中文提示及诊断编号。启动缺失、错误 ABI 通过隔离探针拒绝验证。
- 红灯：旧 C# 逻辑未实际加载相邻 Rust DLL；旧清单不识别 schema 3。绿灯：16 输入向量、2 格式规则、正确位置装载、缺失库与错误 ABI 全通过。Rust 13 单元测试、fmt、Clippy 零警告及 Go 全量测试/vet 通过。
- 独立正式 29 版编译使用 Release DLL、C# 零警告；新清单包含 15 个运行文件，schema 1、2、3 复制和 ZIP 验证通过，缺失 DLL/错误 schema 被拒绝。
- Windows 原生回归：54 目录契约、21 登录配对、8 授权合成观看、24 会话状态及 13 实际 EXE 合成媒体保护、46 原生布局及 22 像素哈希与 27 版完全一致。所有脚本返回 0。
- 新包：`artifacts/windows/x64/dist-v6.12.30.29-dev-rust-core/RemoteLink.exe`；`releases/windows/x64/dist-v6.12.30.29-dev-rust-core.zip` SHA-256 `92ee0bdb8151940fcf15832aac5c1f400f0500f8f1703fb0466f0d2e03735e9f`。
- 随包 DLL SHA-256：`df83c707a7d22a0021bfe5c75ddbdaec301bb5e3ae928ac86f8e56ce2e569b90`。原版本保留，未改默认指针。
- 仅此阶段业务规则已迁移；Android JNI、共享目录完整契约及会话状态机仍待同源回归和迁移。暂不扩展功能。代码质量启发式剩余 170 长行、20 疑似忽略异常；后续继续治理。新阶段未提交、未推送。
