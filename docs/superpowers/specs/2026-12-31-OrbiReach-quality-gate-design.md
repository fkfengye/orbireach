# G1-06 / R6-C 统一质量门禁设计

## 目标与非目标

将 G1 已有的分层、可读性、健壮性、可观测性、可测试性和简洁度要求变为可重复的验收入口。冻结业务功能和权限：不修改客户端运行行为，不增补捕获、输入、后台、网络或设备权限。

## 门禁职责

| 项目 | 实施 | 失败规则 |
| --- | --- | --- |
| 源码债务 | tests/code_quality_audit.py 计量，tests/quality_gate.py 按文件与 quality-debt.json 比较 | 新增、增长或尚未同步收紧的旧债务均退出非零；不是对编码质量的全面证明 |
| Go | gofmt、go test、go vet；按包解析实际 coverprofile | domain、application、ports 每包语句覆盖率 ≥80%，缺失或空分母失败 |
| Rust | fmt、workspace test、Clippy -D warnings、独立 ABI 校验 | 任意错误或警告失败 |
| Rust 生产规则 | Linux 同编译器 LLVM 插桩；仅运行共享集成测试，排除内联单测和集成测试文件的统计 | protocol、session 每 crate 生产 src 行覆盖率 ≥80%，缺文件失败 |
| 跨端契约 | 复用现有 Rust、Go、C#、Java/JNI 契约；Windows DLL 缺失或 ABI 不兼容时拒绝 | 任意失败退出非零；真实设备不在此阶段验收范围 |
| 现有产物 | ZIP CRC/SHA、APK SHA/签名、zipalign、权限清单核验 | 异常不接受；不重新打包或安装 |

入口：Windows 上运行 `powershell -NoProfile -File scripts/test-quality-gate.ps1`（核心模式）。如需完整宿主回归，传入 `-JavaHome`、`-AndroidJsonJar`、`-ConscryptJar` 三项，缺任何一项即失败。

Linux Rust 覆盖率：在匹配工具链安装 llvm-tools-preview 后运行 `python3 tests/rust_core_coverage.py`。仪表化编译与发布库隔离，实际统计只包含 protocol/session 的 src 文件，不将接口占位、未实现平台或其他语言归入覆盖率。Go 的语句与 Rust 的行覆盖率不得混合平均。

CI：新增 .github/workflows/quality-gate.yml；push/pull_request 时 Windows 核心门禁、Linux Rust 生产核心覆盖率并行，GitHub 权限只读。不上传签名密钥、包、日志或本地配置，不部署。Java 双 TLS 宿主回归和包校验仍为本地必验；待构建依赖复现安排后再扩展 CI。远端 workflow 尚未运行，需在明确提交推送后观察。

## 质量债务管理

基线逐文件记录历史长行及疑似空/ignored catch，减少时同步收紧；不得为新代码放宽规则。启发式计量不能代替人工评审、函数职责及依赖边界检查。剩余债务单独记录，不宣称所有实现已达到规范。从质量阶段切换到真机联调须用户批准。
