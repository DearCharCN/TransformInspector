# 向量坐标工具

一个使用 WPF 和 `Viewport3D` 实现的 Windows 桌面工具。

## 运行

双击 `publish/VectorInspector.exe`。程序首次保存时会在可执行文件旁创建：

```text
VectorInspector.config.json
```

移动工具时，请移动整个 `publish` 文件夹，或至少同时移动程序和配置文件。

## 操作

- 鼠标左键拖拽视窗空白区域：旋转坐标系视角。
- 鼠标左键拖拽向量端点白点：旋转向量。
- Inspector 中可以切换左手/右手坐标系、设置视窗向量长度、复制分量。
- 每条显示策略都可独立设置模板、小数点精度和向量长度。
- 模板支持 `{x}`、`{y}`、`{z}` 占位符。

## 编译

在解决方案目录运行：

```powershell
dotnet build VectorInspector.sln
```

生成自包含的 Windows x64 发布版本（发布后请整体移动 `publish` 文件夹）：

```powershell
.\build-release.ps1
```

项目和脚本只使用相对路径；程序使用 `AppContext.BaseDirectory` 定位配置文件，因此可整体迁移。
