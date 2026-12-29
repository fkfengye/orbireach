# RemoteLink v0.3 · 桌面客户端设计调研与改造

调研日期：2026-12-29。参考公开的官方产品与设计资料，提炼通用设计原则；不复刻品牌、图标或界面资产。

| 产品 / 设计系统 | 官方依据 | 吸收的设计原则 | 本次落地 |
|---|---|---|---|
| RustDesk | https://rustdesk.com/docs/en/client/ | 本机 ID 与目标连接并列；快速发现常用操作 | 顶部连接主卡与独立本机识别码卡 |
| AnyDesk | https://anydesk.com/en/features/user-account ; https://support.anydesk.com/docs/settings | 设备为中心的地址簿与身份管理、轻量在线信息 | 设备列表搜索、设备图标、在线标签和可选择行 |
| TeamViewer ONE 新导航 | https://www.teamviewer.com/en-us/global/support/knowledge-base/teamviewer-one/new-navigation-experience-in-teamviewer-one/ | 工作流驱动的导航、聚合支持工具和设备健康状态 | 将远程连接放在首页，设备组/设置、帮助降为次级导航，独立会话状态 |
| 网易 UU 远程 | https://apps.apple.com/cn/app/uu%E8%BF%9C%E7%A8%8B-%E6%B5%81%E7%95%85%E5%8F%AF%E9%9D%A0-%E5%B0%B1%E6%98%AF%E5%A5%BD%E7%94%A8/id1642306791 | 多设备协作、被控授权提示、快速安全连接 | 识别码复制、设备发现、显式授权步骤、可结束会话 |
| Windows Fluent | https://learn.microsoft.com/windows/apps/get-started/best-practices ; https://learn.microsoft.com/windows/apps/design/style/mica | 柔和中性色、层级、圆角、清晰焦点、适配窗口尺寸 | 轻量浅色导航、浅灰基底、卡片、原生键盘焦点和窗口缩放。当前是原生 WinForms 自绘模拟视觉，并非使用 WinUI/Mica API |
| Linear | https://linear.app/changelog/2024-03-20-new-linear-ui ; https://linear.app/now/how-we-redesigned-the-linear-ui | 清晰的信息层级、较少视觉噪声、节制图标与侧栏、高对比 | 单一蓝紫主色、原创线性矢量组件、低强调辅助操作 |

## 视觉方案选择
- **风格**：现代生产力客户端（轻色原生工作台 + 蓝紫连接主卡）。不同于 v0.2 深色大侧栏、硬边表格和平均分配的四矩形。
- **调色**：主色 #4D57E5，基底 #F4F6FA，内容 #FFFFFF，主文字 #171F30，次文字 #5B677D，成功状态 #108461。深蓝到蓝紫的主卡只用于高优先级连接。
- **层级**：远程连接位于左上一级操作区；本机身份独立；下方设备列表占主要宽度；会话权限、步骤及结束入口在右侧。
- **细节**：原创矢量设备图标、可聚焦圆角按钮、头像式设备小图标、在线状态 pill、明确的搜索输入与完整 ID 复制；中性、克制且不做装饰性过载。
- **原生边界**：主界面仍是 Windows Forms。独立会话窗口仅使用 WebView2 本地媒体适配器，不启动外部浏览器；保留窗口系统边框、键盘和系统缩放。改造不改变传输协议、认证或授权。

## 已验证
默认 1240×792、最小 1060×740 的真实原生窗体程序绘制；默认和最小窗体的完整识别码显示。8 项界面测试（设备组上线、真实测试设备发现、搜索/清空/无匹配、自动填入完整 ID、两种窗体渲染）通过，另 8 项 WebRTC 原生会话测试通过（只使用合成画布；没有采集真实桌面）。未实现原生系统级键鼠或公网自动穿透；不将测试设备误认为真实远程物理设备。
