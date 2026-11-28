# 肥鱼阅读器 · WPF 重写进度

> 最后更新：2026-11-29 01:00
> 分支/目录：`default-workspace\feiyu-reader-wpf`（新项目，尚未进 git）
> 旧版：`feiyu-reader-release`（.NET Framework 4.8 + WinForms，v2.1.0，仍在 GitHub）

---

## 一、为什么要换框架

| 维度 | 旧（WinForms / .NET Framework 4.8） | 新（WPF / .NET 8） |
|---|---|---|
| 高 DPI | 未感知，125% 下位图放大，字发虚 | **DPI 感知 + 矢量渲染**，同一字号任意缩放下清晰 |
| 字体 | `RichTextBox` 字体更换要重建控件，行高难控 | `FlowDocument` 原生排版，`LineHeight` / 段间距可精确控制 |
| 滚动 | `RichTextBox` 行级滚动，做像素平滑要靠 `EM_SETSCROLLPOS`（边界不稳，已放弃） | `ScrollViewer` **天然像素滚动** + 惯性，还有 `IsDeferredScrollingEnabled` 开关 |
| 主题 | 自绘按钮 + 手动重绘各处 | `DynamicResource` 换画刷，整窗即时生效，零重绘代码 |
| 后续 | 只能 Windows | 同一套逻辑可迁 Avalonia 跨平台 |

## 二、当前状态

### 已完成（代码已写好）
- [x] 项目骨架：`FeiyuReader.csproj`（net8.0-windows / UseWPF / 单文件发布参数）
- [x] `App.xaml` + `App.xaml.cs`：浅色/深色两套画刷 + `ApplyTheme()` 动态切换
- [x] `MainWindow.xaml`：DSH 风格布局（顶栏 / 左侧目录卡 / 正文卡 / 页脚），圆角按钮样式
- [x] `MainWindow.xaml.cs`：
  - 打开文件（按钮 / 拖放 / 命令行参数 `FeiyuReader.exe "x.txt"`）
  - `TextExtract.FromFile` 复用旧解码逻辑（编码识别、docx/epub/html/rtf）
  - `FlowDocument` 渲染：一行一段、章节标题加粗、`LineHeight = 字号 × 1.9`
  - 章节目录 `Regex` 识别 + 点击 `Paragraph.BringIntoView()` 跳转
  - 最近阅读列表（复用 `Core\History.cs`）
  - 字体族下拉（枚举系统字体）+ `A-`/`A+` 字号
  - 阅读进度：`ScrollableHeight` 比例 × 100000 存取
- [x] `Core\TextExtract.cs`、`Core\History.cs`：从旧版复制，命名空间改 `FeiyuReader.Core`

### 待完成（按优先级）
1. **编译通过**（首要）：等 .NET 8 SDK 装好后 `dotnet build`，修编译错误
   - 已知风险点：`Reader.ApplyTemplate()` 后 `ScrollViewer` 不一定存在 → 需在 `Loaded` 里用 `Dispatcher.BeginInvoke` 再找一次
   - `FlowDocument.LineHeight` 单位是设备无关像素，需与实际字号匹配
2. **图片查看**：WPF `Image` + `ScaleTransform`/`TranslateTransform`，滚轮以光标为中心缩放
3. **联网搜索**：`Core\WebSearch.cs` 可直接复用（纯 `HttpWebRequest`，无 WinForms 依赖），UI 用 `ListBox` + 搜索框
4. **编码手动切换**：顶栏 `ComboBox`（自动 / UTF-8 / GBK / Big5 / UTF-16）
5. **快捷键**：`Ctrl+O` `Ctrl+F` `Ctrl+T` `T` `C` `Esc` `+/-`
6. **字体持久化**：`config.ini`（沿用旧格式，`fontFamily` / `fontSize` / `theme` / `width` / `height`）
7. **大文件性能**：当前"一行一段"对 10MB 以上文本会卡（段落对象太多）→ 改成按章节分页或 `VirtualizingStackPanel` 虚拟化
8. **发布**：`dotnet publish -c Release -r win-x64 --self-contained false /p:PublishSingleFile=true`
9. **替换旧仓库**：新项目进 git（分支 `rewrite/wpf`），CI 出 zip，README 双版本说明

## 三、目录结构

```
feiyu-reader-wpf/
├── FeiyuReader.csproj        # net8.0-windows, UseWPF, 单文件发布
├── App.xaml / App.xaml.cs    # 主题画刷 + ApplyTheme
├── MainWindow.xaml           # 界面布局与样式
├── MainWindow.xaml.cs        # 打开/渲染/目录/字体/进度
├── Core/
│   ├── TextExtract.cs        # 多格式取文本 + 编码识别（复用旧版）
│   └── History.cs            # 最近阅读存储（复用旧版）
└── assets/icon.ico
```

## 四、构建与运行

```powershell
# 需要 .NET 8 SDK（本机原本只有运行时，正在用 dotnet-install.ps1 安装到
# %LOCALAPPDATA%\Microsoft\dotnet）
$env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"
cd feiyu-reader-wpf
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained false
# 产物：bin\Release\net8.0-windows\win-x64\publish\FeiyuReader.exe
```

运行自测：`FeiyuReader.exe <某个 txt>`，检查目录/字体/主题/进度。

## 五、踩坑记录（WPF 特有）

- `FlowDocumentScrollViewer` 内部的 `ScrollViewer` 在模板应用后才存在；`Loaded` 里找不到就
  `Dispatcher.BeginInvoke(..., DispatcherPriority.Loaded)` 再找。
- WPF 没有内置字体对话框；要么用 `System.Windows.Forms.FontDialog`（需 `UseWindowsForms`），
  要么自建（当前方案：字体族 `ComboBox` + `A-/A+` 字号）。
- `FlowDocument` 每行一个 `Paragraph` 在长文本下内存/布局开销大，是后续性能改造重点。
- 单文件发布必须指定 `RuntimeIdentifier`，否则 `PublishSingleFile` 报错。
- 旧版图标 `assets/icon.ico`（多尺寸）可直接用作 `ApplicationIcon`。

## 六、结论与建议

- 框架升级方向是对的：**DPI 清晰度、字体控制、滚动平滑**这三个旧版最难的地方，WPF 基本是免费的。
- 但完整重写（含搜索/图片/多格式/历史）工作量约等于旧版 3k 行的 70%，建议分两批：
  1. 先把"能读、能记住进度、主题字体正常"做扎实并发布一个 `3.0.0-preview`；
  2. 再把搜索与图片迁移过去，最后替换主线。
- 旧版 v2.1.0 保持可用，不动。

---

## 七、验证结果（2026-11-29 01:15 更新）

- .NET 8 SDK：通过 `winget install --source winget Microsoft.DotNet.SDK.8` 装上（8.0.428），
  `dotnet-install.ps1` 方式下载卡住 0 字节，已放弃。
- 编译：`dotnet build -c Release` **成功**（0 错误，2 个无害警告）。
- 运行：`FeiyuReader.exe <txt>` 正常显示目录（3 章）、正文、页脚状态与进度。
  截图：`screenshot-wpf2.png`（物理 1475×975，125% 缩放下文字为矢量渲染，明显比 WinForms 版清晰）。
- 发布：`dotnet publish -c Release -r win-x64 --self-contained false /p:PublishSingleFile=true`
  → **534 KB** 单文件 exe（框架依赖，需 .NET 8 Desktop Runtime）。
  注意：`EnableCompressionInSingleFile` 仅对 self-contained 有效，已从 csproj 移除。
- 已改代码：`Core\TextExtract.cs` 的 RTF 分支由 WinForms `RichTextBox` 改为 WPF
  `TextRange.Load(fs, DataFormats.Rtf)`，核心逻辑零依赖 WinForms。

## 八、下一步（按此顺序接着做）

1. 图片查看（`Image` + `ScaleTransform`/`TranslateTransform`，滚轮以光标为中心缩放）
2. 联网搜索（复用 `Core\WebSearch.cs`，UI 加搜索框 + 结果 `ListBox`）
3. 编码下拉（自动 / UTF-8 / GBK / Big5 / UTF-16）→ `TextExtract.FromFile(path, forced)`
4. 快捷键与配置持久化（`config.ini`，键名沿用旧版：`fontSize`/`fontFamily`/`theme`/`width`/`height`）
5. 大文件性能：一行一段改为按章分段或虚拟化
6. 发布到 GitHub：分支 `rewrite/wpf` → 预览 release `3.0.0-preview`

## 九、第二轮完成（2026-11-29 02:00）

- [x] **图片查看**：`Image` + `ScaleTransform/TranslateTransform`；滚轮以光标为中心缩放（0.05×~16×）、
  左键拖动平移、双击在适应/1:1 间切换；左侧列出同目录图片（本机 66 张实测正常）。
- [x] **联网搜索**：`Core\Search.cs` 重写（原版依赖 `System.Web.Extensions`，.NET 8 已移除该程序集）：
  - 百度百科（Bing `site:` 限定 + 解码跳转链接）→ 维基百科兜底；
  - 可选 Serper(Google) Key；
  - 浏览器兜底走百度。
  - 控制台实测：查询「量子力学」→ 来源 百度百科，词条 URL 正确解码。
- [x] **编码切换**：顶栏下拉「自动识别 / UTF-8 / GBK / Big5 / UTF-16」，切换后自动重开；
  加了 `System.Text.Encoding.CodePages` 包并在 `App` 静态构造里注册 Provider（否则 GBK 报错）。
- [x] **快捷键**：`Ctrl+O` 打开、`Ctrl+F` 聚焦搜索、`Ctrl+加/减` 字号、`T` 主题、`Esc` 清空/退出搜索。
- [x] **配置持久化**：`config.ini`（`fontSize`/`fontFamily`/`theme`/`width`/`height`/`proxy`/`serperKey`），
  目录可用 `FY_HISTORY_DIR` 覆盖。
- [x] **正文自动换行**：按 `Reader.ActualWidth` 设置 `Document.PageWidth` / `ColumnWidth`，窗口缩放不再横向溢出。
- [x] 发布：单文件 **" + $size + " KB**（框架依赖，需 .NET 8 Desktop Runtime）。

### 遗留
1. 搜索框没有占位提示文字（纯空框），可加灰色 hint。
2. 大文件仍是"一行一段"，10 MB 以上会吃内存（下一步做按章分段/虚拟化）。
3. 图片不支持 webp（WPF `BitmapImage` 原生不支持，需引入 `WebP` 解码库或走 WIC 互操作）。
4. 尚未出 GitHub preview release（代码已在 `rewrite/wpf` 分支）。

## 十、大文件卡顿修复（2026-11-29 02:40）

**问题**：打开《斗破苍穹》（约 5–10 MB）后界面卡死、不响应。

**根因**：正文用 `FlowDocument`，且**每行一个 `Paragraph`**。5 MB 文本 ≈ 8 万行 ≈ 8 万个排版对象，
WPF 的 `FlowDocument` 不做虚拟化，全部测量排版 → 主线程直接堵死。

**改法**：正文换成**虚拟化 ListBox**：
- `ListBox` + `VirtualizingPanel.IsVirtualizing=True` + `VirtualizationMode=Recycling` + `ScrollUnit=Pixel`
- 每行一个轻量 `LineItem {Text, IsChapter}`，只创建可见行的容器
- 章节加粗用 `DataTrigger`，不重建对象
- 分行 + 章节识别只在**后台线程做一次**（旧版 split 了两遍）
- 加载时显示遮罩提示，`async/await` 保证 UI 不冻结
- 目录跳转改用 `ListBox.ScrollIntoView(item)`
- 进度仍按滚动比例存（`ScrollViewer` 像素偏移）

**实测（5.7 MB / 80,001 行 / 4,000 章）**：

| 指标 | 结果 |
|---|---|
| 载入耗时 | **74 ms** |
| 窗口响应（WM_NULL 往返） | **1–4 ms** |
| 30 次 PageDown | 17 ms |
| 内存占用 | 141–157 MB |
| 对比：旧 WinForms 版同文件 | 响应 3 ms / 101 MB（本来就够用） |

### 附带变化
- `FlowDocumentScrollViewer` 移除，`PageWidth/FitDocumentWidth` 相关逻辑删除
- 行间距改为 `TextBlock.Margin`（模板里统一 12px，章节行上下 14px）

## 十一、正文选中与右键搜索（2026-11-29 03:00）

**问题**：WPF 版正文用 `TextBlock` 渲染，天生不可选中，所以旧版的"选中关键词右键联网搜索"没了。

**改法**：
- 每行换成**只读透明 `TextBox`**（`IsReadOnly=True`、`BorderThickness=0`、`Background=Transparent`）：
  可选中、可 `Ctrl+C`、双击选词，外观与纯文本一致；虚拟化下只实例化可见行，性能不受影响。
- 右键菜单在**代码里创建**（`ContextMenu` + `PlacementMode.MousePoint`），
  因为在行内设 `ContextMenuService.IsEnabled=False` 会连父级菜单链一起关掉（踩过）。
- 菜单三项：用所选内容联网搜索 / 在浏览器里搜索所选内容 / 复制；
  没选中文字时回退为"焦点所在行的整行文字"。
- 正文 `TextBox` 会吞掉 PageUp/PageDown，统一在 `LineList.PreviewKeyDown` 里交给滚动条处理。

**实测**：双击选中「水」→ 右键 → 用所选内容联网搜索 → 搜索框自动填入「水」，
左侧返回「结果 2 条 · 百度百科」（水 / 水（汉语文字））。

截图：`shot-ctxmenu3.png`（菜单）、`shot-ctxsearch.png`（搜索结果）。

## 十二、面板模式补全（2026-11-29 03:30）

**用户反馈的两个缺失**：
1. 搜索后无法返回目录；
2. 打开文件后找不到「阅读历史」入口。

**改法**：左侧面板引入四种模式 `ListMode { Toc, Images, Search, History }`，
标题行右侧按模式显示两个按钮：

| 模式 | 按钮 | 说明 |
|---|---|---|
| 目录 / 同目录图片 | 「最近阅读」 | 随时切到历史列表 |
| 搜索结果 / 最近阅读 | 「← 返回目录」 | 恢复到目录或图片列表 |

- 历史列表**单击即打开**（旧版是双击），双击也一样；
- 搜索结果仍是**双击**用浏览器打开；
- 返回逻辑：图片模式回图片列表，文本模式回章节目录，都没内容则回历史。

**实测**：目录(40章) → 点「最近阅读」→ 历史 4 条 → 点「← 返回目录」→ 回到目录(40章)；
搜索出结果后同样出现「← 返回目录」，点击恢复目录。
截图：`t2-history.png`（历史）、`t4-search.png`（搜索）、`t5-searchback.png`（返回后）。

## 十三、webp / 免运行时 / 正文查找（2026-11-29 04:00）

### 1. webp 支持
`BitmapImage` 不支持 webp，改用 **`BitmapDecoder.Create`（WIC）** 加载：
```csharp
var decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
return decoder.Frames[0];
```
顺带覆盖多页 tiff。实测：900×600 webp 正常显示（`截图-webp.png`）。

### 2. 免运行时（self-contained）版本
```
dotnet publish -c Release -r win-x64 --self-contained true `
  /p:PublishSingleFile=true /p:EnableCompressionInSingleFile=true `
  /p:IncludeNativeLibrariesForSelfExtract=true
```
产物 **68.7 MB** 单文件，压缩包 63.4 MB；从临时目录直接运行验证通过（响应 4ms）。
另保留框架依赖版（0.55 MB，需 .NET 8 Desktop Runtime）。

### 3. 正文查找 / 高亮
- 顶栏新增「查找」按钮，`Ctrl+F` 打开查找框（`FindDialog`），`Shift+Ctrl+F` 仍聚焦联网搜索框；
- 输入关键词回车/点上下去：滚动到命中行，并在该行 `TextBox` 里**选中命中文字**（即高亮）；
- 逐行查找、循环回绕；命中计数与"没有找到"提示在查找框内显示。
- 踩坑：`ItemContainerGenerator.ContainerFromItem` 返回的是 **`ListBoxItem`**（不是 `ContentPresenter`），
  之前强转成 `ContentPresenter` 拿到 null，导致"能滚动但选不中"。

实测截图：`find-test2.png`（「拖影」被选中）。

## 十六、可自定义「书源」按钮（2026-11-29 06:00）

需求：点一下就能去找书。**Z-Library 不做**（盗版书站，不做一键入口）。

做法：顶栏「书源」按钮，弹出菜单列出 `config.ini` 里的 `source=名称|网址`，点开后浏览器打开，
网址里的 `{q}` 会替换成「正文选中文字」或「搜索框内容」（URL 编码）。

首次运行内置 4 个合法书源（可自行增删改）：
- 豆瓣读书（查书）
- 古登堡计划（公版书免费下载）
- Open Library（借阅/查书）
- 中国国家图书馆（检索）

菜单底部有「编辑书源…（打开 config.ini）」。

配置示例：
```ini
source=豆瓣读书|https://search.douban.com/book/subject_search?search_text={q}
source=我的书库|https://example.com/search?q={q}
```

版本号 3.1.0。

## ⚠️ 本地专用功能（未发布）

「书源」按钮（`source=名称|网址`）**仅保留在本地**，没有提交到 GitHub、也没有发 Release。
原因：这类"一键找书"入口容易被当作盗版渠道，有人因此被起诉；发布到公开仓库有法律风险。

- 本地代码：本目录（`feiyu-reader-wpf`）
- 远端 `main` 已回退到 `3433117`（3.0.0，无书源）
- 本地分支 `local/sources` 保留该提交供回看

## 十七、界面美化：标题图标 + 多套配色（2026-11-29 06:40）

1. **左上角应用图标**：标题「肥鱼阅读器」左侧加 46×46 圆角底衬 + 38×38 图标，
   图标用 256px PNG（`assets/logo.png`，由 app 图标同源生成），底衬颜色随配色方案变化（`LogoBackBrush`）。
   - 踩坑：直接引用 `.ico` 会取到小尺寸帧发糊；用 `Resource` 打包 PNG 更清晰。
2. **配色方案**：`App.Schemes` 六个方案（深海蓝 / 松石绿 / 琥珀橙 / 玫瑰红 / 紫罗兰 / 石墨灰），
   每套提供浅色、深色两个主色；顶栏新增「配色」下拉，切换即时生效并写入 `config.ini` 的 `scheme=`。
   - 悬停底色与图标底衬由「卡片色 × 主色」混合生成，整窗观感统一。
3. 修复：`FillSchemes()` 需在 `LoadConfig()` 之后调用一次，否则下拉不回填已保存的配色。

版本 3.2.0。

## 十八、背景配色 + 可调护眼模式（2026-11-29 07:10）

1. **背景配色**：`App.Palettes` 五套（经典白 / 羊皮纸 / 护眼绿 / 冷雾蓝 / 纯白），
   每套含浅色、深色各自的底色/卡片色/分割线；顶栏新增「背景」下拉，切换即时生效，存 `config.ini` 的 `bg=`。
2. **护眼模式**：`EyeOverlay`（`#FFB74D` 暖色罩，`IsHitTestVisible=False`，ZIndex 99）覆盖整窗，
   - 顶栏「护眼」按钮：点击开/关（默认 40%），**右键弹出强度滑杆**（0~100，步进 5）；
   - 强度映射到不透明度上限 0.35，保证文字可读；
   - 存 `eyeCare=`，重启保留；按钮上显示当前强度。
3. 配色下拉 + 背景下拉都在启动时从配置回填（`FillSchemes` / `FillPalettes` 需在 `LoadConfig` 之后调用）。

版本 3.3.0。
