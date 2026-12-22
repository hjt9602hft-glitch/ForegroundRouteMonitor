# 前台线路监控（ForegroundRouteMonitor）

Windows 透明悬浮窗：显示**当前前台软件**走的是 **VPN 节点**还是**直连**，以及节点国家和 PING。

- 前台进程名、线路（VPN / 直连 / 分流）、节点国家、PING
- 节点国家通过 GeoIP 查询该节点 IP，**不会默认显示美国**
- 不需要管理员权限，不安装驱动

## 系统要求

Windows 10 / 11 x64。自包含发布包已内置运行时，**无需安装 .NET**，解压即可运行。

## 使用方法

1. 从 [Releases](https://github.com/hjt9602hft-glitch/ForegroundRouteMonitor/releases) 下载 zip 并解压（无需安装 .NET）。
2. 把 `route-rules.example.json` 复制一份，改名为 `route-rules.json`，放在 `RouteMonitor.Overlay.exe` 同一目录。
3. 按自己的代理软件修改 `ListenPort`（v2rayN 常见 HTTP 为 `10809`，SOCKS 为 `10808`，以你本机设置为准）。
4. 运行 `RouteMonitor.Overlay.exe`。

不要在 `route-rules.json` 里填写 UUID、密码、订阅链接或真实节点密钥。`NodeAddress` 和 `DisplayName` 可留空：程序会自动识别节点，国家名由 GeoIP 查询得到。

### 配置示例

```json
{
  "v2rayn-sample": {
    "ProxyProcess": "xray.exe",
    "ListenPort": 10808
  }
}
```

样例里的端口只是占位符，必须改成你本机实际监听端口。

### 拖动与缩放

- 鼠标移到悬浮窗上，出现左侧手柄后可**拖动移动**位置。
- 拖动**右下角**可缩放字体（约 1×–3×）。
- 位置和缩放会自动保存。

## 线路如何判定

程序观察前台进程的连接，以及本机代理内核（如 xray / sing-box）的外连：

- 当前前台流量走节点 → 显示 `VPN·<国家>`（国家来自 GeoIP，不是写死的美国）
- 当前前台流量走直连 → 显示 `直连·本机`
- 节点与直连新流量混在一起、无法区分 → 显示 `代理·v2rayN（分流）`
- 节点上只有空闲保活、前台实际在走国内直连 → 显示直连，不会因为“节点连着”就报 VPN

可选字段 `DisplayName` 会覆盖 GeoIP 结果；不填则始终按 IP 查询国家。

## 从源码构建

安装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)：

```powershell
dotnet test ForegroundRouteMonitor.sln
dotnet publish src/Overlay/RouteMonitor.Overlay.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

## 许可证

[MIT](LICENSE)
