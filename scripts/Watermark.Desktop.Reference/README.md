# 原版桌面视觉参照

在 Windows 浏览器中渲染原版 `WMDesktopModeInspector`、`WMExportPanel`、Masa 按钮和公共数值组件，保留编译后的 CSS 隔离属性，按 WPF 宿主 `index.html` 的顺序加载原始样式。不会复制或修改组件 CSS。工作区外围使用最小四栏容器，挂载 `MainViewOSX` 的真实 CSS 隔离属性；它用于测量栏宽，不代表整个工作台的功能或视觉验收。

从仓库根目录运行：

```powershell
dotnet build scripts/Watermark.Desktop.Reference/Watermark.Desktop.Reference.csproj -c Release -m:1
dotnet run --project scripts/Watermark.Desktop.Reference/Watermark.Desktop.Reference.csproj -c Release --no-build
```

打开 `http://127.0.0.1:5127/compare`，浏览器会分别在八个独立 iframe 视口中测量原版工作区宽度（900、1000、1119、1120、1121、1280、1360、1920px），以及 310/340px 导出面板。也可打开 `/?inspector&w=340&h=820&id=export-340` 单独查看面板。探针等待字体和布局完成，将 DOM 尺寸、计算样式和视口信息写入 `artifacts/test-results/original-browser-*.json`。截图通过正常浏览器界面查看。

测试页使用静态服务端组件渲染、固定一张虚拟照片及模拟 JS/触觉服务。不会调用照片渲染、文件选择、账号或真实导出；交互行为仍由工作台测试验证。参照页没有加载 Blazor 交互运行时，所以不用于滑条等交互验收。字体解析、浏览器版本及缩放会影响文字像素，JSON 会记录声明字体和设备缩放；单凭该记录不能证明各平台字体像素相同。
