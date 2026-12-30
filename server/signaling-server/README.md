# OrbiReach 信令服务

已有 Go 控制面、设备身份、配对、证书准入、观看会话与兼容 HTTP/JSON 适配器。模块保持原有 Go 导入路径，通过根 go.work 纳入 Monorepo。入口：cmd/remote-hub；本机诊断与公开证书工具保留在 cmd 目录。

从仓库根执行：go -C server/signaling-server test ./... 和 go -C server/signaling-server vet ./...。
