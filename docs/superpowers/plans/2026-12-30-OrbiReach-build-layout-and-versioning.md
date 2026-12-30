# OrbiReach 构建产物目录与日期版本规则

日期：2026-12-30（北京时间）。用户已确认日期式版本编号及平台目录分离。

## 1. 目录约定

```
orbireach/
  desktop/                       # Windows 源码、资源、媒体、测试、构建脚本
  artifacts/
    windows/
      x64/
        dist-v6.12.30.01-dev-enrolllab2/
          RemoteLink.exe         # 可直接运行
          RemoteLink.exe.config
          remote-hub.exe
          certificate-inspect.exe
          enrollment-lab.exe
          WebView2 DLL / notices
          media/
          build-manifest.json
        latest-dev.txt           # 成功构建后更新
        archive/dist-v0.4.0-dev-*  # 历史构建原名归档
  releases/
    windows/                     # 预留正式 ZIP / 安装包，不自动发布
  .cache/                        # 编译缓存、临时测试输出
```

根据用户后续明确要求，原 `desktop/dist-*` 目录整体原名归档到 `artifacts/windows/x64/archive/dist-*`，根目录历史 Hub 保存为 `artifacts/windows/x64/archive/legacy-hub/remote-hub.exe`。使用 `desktop/archive-legacy-builds.ps1` 先预览、`-Apply` 明确执行；拒绝覆盖和正在执行的历史程序，逐个检验迁移前后主 EXE 的 SHA-256。不删除、不重命名历史版本。新构建不再写入 desktop。根启动器优先使用最新新布局构建；无新布局时兼容归档的 v0.3.2 或尚未迁移的旧路径。开发启动器仅使用新布局，不静默回退到历史程序。

## 2. 版本规则

`dist-vY.MM.DD.NN-dev[-feature...]`

- `Y`：年份最后一位，例如 2026 → 6。
- `MM.DD`：本机 Windows 当地日期，两位月份/日期。2026-12-30 → 6.12.30。
- `NN`：当日两位递增编号，01–99；不同功能共用同一编号序列，跨日从 01 开始。
- 功能后缀保留现有开发命名习惯，如 `dev-watchdog`、`dev-enrolllab2`。显式指定新名称时需使用当天下一可用编号，不允许同编号不同后缀重复。并发构建使用排他文件句柄串行分配，编号耗尽失败而非回绕。失败的未发布暂存目录不占已完成编号。
- 新清单保留完整本地日期和源码提交信息，以便区分十年后的相同短年份标签。旧日期版本不人为改写。

首个新布局实际构建：`artifacts/windows/x64/dist-v6.12.30.01-dev-enrolllab2/RemoteLink.exe`。

以后构建：
```powershell
powershell -NoProfile -File .\desktop\build-v0.4.0-dev.ps1 -Feature dev-watchdog
# 自动取下一编号；如当天已经存在 .01，生成 .02-dev-watchdog
```

或显式指定当日下一编号：
```powershell
powershell -NoProfile -File .\desktop\build-v0.4.0-dev.ps1 -OutputName dist-v6.12.30.02-dev-watchdog
```

以上 .02 为格式示例，实际编号以当日已有产物序列为准。原 `-OutputName dist-v0.4.0-dev-xxx` 仍可作为后缀提示，自动分配日期号。历史 `build-v0.3.2.ps1` 是兼容脚本，重建当前源码至日期式 dev-legacy-rebuild 目录，而不是伪造原 v0.3.2 发行版。

## 3. 构建与安全验证

统一构建脚本 `desktop/build-windows.ps1`，序号规则 `desktop/windows-build-number.ps1`，清单及隔离复制 `desktop/windows-runtime-manifest.py`，启动路径解析 `desktop/resolve-windows-build.ps1`。先建立新的暂存目录，只生成清单列出的 13 个运行文件，再校验并发布为版本目录；不覆盖既有版本，不复制 `.runtime`、日志、证书、审批或真实身份数据。构建产物和正式发布目录明确 Git 忽略，README 例外。显式执行 `desktop/package-windows.ps1` 从最新或指定的新布局清单生成本地开发便携 ZIP 和 SHA-256 校验文件，放在 `releases/windows/x64/`。仅包含清单运行文件及清单，不包含运行时数据；不创建安装包，不发布 GitHub Release。

验证用 `desktop/test-build-layout.ps1`：当日 .01、跨功能 .02、显式下一编号、重复编号拒绝、非法路径拒绝、跨日重置和 99 上限。旧版验收路径在历史技术文档中按当时结果保留，新的运行测试以新清单和新解析器为准。


实际 .01 运行包已根据清单复制 13 个运行文件到仓库之外的独立临时目录有效验证实际 EXE 及相邻 Hub 镜像路径、13 项原生合成媒体、17 项 HTTP 检查，媒体资源、配置、许可通知和清单文件 Git 忽略通过。未采集用户屏幕。
