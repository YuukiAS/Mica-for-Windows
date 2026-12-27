# LocalSend v2.2 · Windows 隔离收发

CUHK Workstation 按 [TODO](../TODO.md) 自取，基线 `origin/main` 的 `b160b72`，分支 `work/workstation-localsend-transfer`。仅改 `prototypes/localsend-transfer/`、本任务和根目录 `STATE.md` 的本机小节。不依赖其他 PR 或尚未提供的跨端契约。

## 范围和验收

- 依据 [PR #2](https://github.com/YuukiAS/Mica-for-Windows/pull/2) 的 D-MICA-WIN-003 和 [LocalSend v2.2 上传接口](https://github.com/localsend/protocol#4-file-transfer-http-aka-upload-api) 使用 C# 实现进程内发送与接收，用 WPF-UI 演练。无套接字、无局域网扫描或真实设备连接，不接管系统、剪贴板或用户文件。
- 固定合成数据，双向演练请求、全部或部分接收、拒绝、取消、进度、同名避让和安全重试。拒绝时不传内容，取消时不发布在途文件。测试会话和文件令牌、错误身份与不安全路径。仅在程序创建的隔离目录中生成并回读样例。
- 用户在场项包括真实设备配对与身份校验、受控断外网互通、系统分享和资源管理器菜单。协议兼容边界、未验项和后续步骤记入本机 STATE。

## 交接

本机隔离原型已完成，[PR #7](https://github.com/YuukiAS/Mica-for-Windows/pull/7) 已按 [Claude 首轮七项意见](https://github.com/YuukiAS/Mica-for-Windows/pull/7#issuecomment-8132753434) 修正，待再次只读复审。Release 构建 0 警告、0 错误，96 项协议和收件检查、92 项原生 WPF 检查全部通过。已重开两份同名记录、校对 CSV 首尾与 20,001 行、旧收件及单选批次。拒绝、取消、关闭与模拟中断未发布在途文件。复审后补测了点开头重名、签发时撤回、空闲回收、迟到取消、跨设备请求、暂存清理、预览上限、零字节单项和版本范围。仅模拟串行上传，未开放网络或系统集成，也未实现内容校验和、TLS 与真实身份认证。详见[演练步骤和三张截图](../prototypes/localsend-transfer/README.md)与[本机 STATE](../STATE.md)。
