# OrbiReach 原创应用标识

深靛蓝底、青色与蓝紫色双轨、中央连接桥构成抽象 O 形，代表跨设备双向互联；不使用第三方品牌或素材。前景落在 Android 自适应图标安全范围内，系统可自行裁为圆形/方圆形。

- orbireach-icon.png：512px 通用预览。
- OrbiReach.ico：16～256px 多尺寸 Windows 候选资源，尚未替换桌面端现有图标。
- clients/android/app/src/main/res：Android 自适应层、五个密度的回退图标及 launcher 引用，已实际集成 Android 16。
- scripts/build/generate_brand_icon.py：可复现场源生成脚本（Pillow、NumPy，仅生成资产时需要；正常 Android APK 构建直接使用已生成资源）。
