# API 服务边界

现有 HTTP/JSON 兼容 API 位于 signaling-server/internal/adapters/httpapi，由同一个 Go 进程提供。账号、设备管理、审计等独立 API 服务尚未拆分部署，功能冻结期间不新增或伪装实现。
