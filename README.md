# 划知

**按 `Alt + Q`，框住看不懂的内容，按回车看解释。** 也可以先输入问题，回答后接着追问。

**[下载划知 · Windows 11 x64](https://github.com/C-i-Q/HuaZhi/releases/download/v1.3.0/HuaZhi-windows-x64-v1.3.0.zip)**　[查看版本说明](https://github.com/C-i-Q/HuaZhi/releases/latest)

![用划知框选打印队列中的 FIFO，查看“先进先出”的解释](docs/preview.png)

## 第一次使用

1. **打开软件**：解压下载的 ZIP，双击 `HuaZhi.exe`，无需安装。
2. **连接 AI**：把服务商给的 `Base URL` 和密钥分别填入 **API 基础地址** 和 **API 密钥**，顺序不限。按服务商文档选择 `Chat Completions` 或 `Responses`，也可以粘贴完整接口地址，让划知自动选择格式。
3. **选择模型**：点 **获取模型**，搜索并选择支持图片和流式回答的模型，点 **保存并启用**。获取时再点一次可以取消，也可以手填模型 ID。

以下域名仅作示例。使用时替换成你的服务商给出的地址，保留原有路径。文档里没有 `/v1` 就不用添加。

| 服务商文档里的完整接口地址 | 对应的基础地址 | 格式 |
| --- | --- | --- |
| `https://api.example.com/v1/chat/completions` | `https://api.example.com/v1` | `Chat Completions` |
| `https://api.example.com/openai/responses` | `https://api.example.com/openai` | `Responses` |

划知需要自备 API，使用费用由服务商决定。只改快捷键时，无需重新填写 API 设置。

## 常用操作

- **托盘图标**：单击打开设置或回到当前问答，双击开始框选，右键打开菜单。
- **改快捷键**：点设置顶部的键帽，按住 `Ctrl` 或 `Alt`，再按字母、主键盘数字或 `F1`–`F11`，可加 `Shift`。按 `Esc` 取消录入，点 **恢复默认** 换回 `Alt + Q`。保存成功后才生效。若组合已被占用，请换一个。
- **查词或提问**：回车后先看结论，再看原因或例子。也可以输入“只给答案”或“分步讲解”再回车。按 `Esc` 取消。
- **继续追问**：回答完成后，点 **详细解释** 或 **举个例子** 会直接发送对应问题，保留输入框里的草稿。生成时可以预写，回答完成后再按回车发送，草稿不会自动提交。
- **阅读回答**：支持标题、列表、代码块和简单公式的上下标。复杂公式保留原文；**复制回答** 会复制模型返回的原文。
- **移动窗口**：拖动浮图，提问框和回答窗会跟着移动。
- **联网查证**：点输入框旁的地球图标开启。回答显示“已联网”时，点 **来源** 查看网页。
- **更新软件**：启动时自动检查。有新版时，可选 **立即更新** 或 **稍后**。确认后会自动下载安装并重启。点击设置页的版本号可重看更新说明。

从 **v1.1.0** 升级：先退出旧版，用下载包里的 `HuaZhi.exe` 替换原文件，原设置会保留。从 v1.2.0 起可在应用内更新。

<details>
<summary>哪些内容会发送出去？</summary>

- 框选时在本机临时冻结屏幕。确认提问后，才向你配置的 AI 服务发送选区原图、说明和问题。移动浮图不会重新截屏。追问会附带同一选区、初始问答和最近最多三轮对话。划知不保存截图或聊天记录。
- 智能联网默认关闭。开启后，必要时会把简短关键词交给 Bing 搜索，再把网页摘要交给 AI。关键词可能包含选区里的文字，处理私人内容时请关闭联网。
- 点击 **获取模型** 时，划知只向当前填写的服务查询 `/models`，并用该服务的 API 密钥认证。模型列表无法保证每个模型都能看图。设置保存在 `%LOCALAPPDATA%\HuaZhi\settings.dat`，由当前 Windows 账户加密保护。
- 每次启动向 GitHub 查询正式版本，检查和下载均不附带密钥、截图或对话。只有点 **立即更新** 才会下载。程序会校验安装包、版本和文件身份，更新说明的展示记录只保存版本号。

</details>

<details>
<summary>接口设置与常见问题</summary>

- 地址要用 HTTPS，不带账号、查询参数或锚点。划知会按所选格式拼接一次 `/chat/completions` 或 `/responses`，手动切换格式以你的选择为准。服务须支持 Bearer 认证。
- 再次打开设置时，输入框会显示已保存的 API 基础地址和模型 ID，密钥只显示固定数量的圆点。遇到 401 或 403，请检查密钥和模型权限。
- 更换服务时，可以先填新密钥再改地址，最后确认模型 ID。已保存或已用于获取模型的密钥只适用于原服务。
- **高强度思考**默认关闭。开启后，Chat Completions 使用 `thinking.type=enabled` 和 `reasoning_effort=high`，Responses 使用 `reasoning.effort=high`。若服务不支持，请保持关闭。
- 启动时优先响应框选和获取模型。更新检查中断或失败时，点设置页的 **重新检查** 即可。更新需要程序所在文件夹可写，请先解压再运行。

</details>

<details>
<summary>开发者：构建和测试</summary>

Windows 11 x64，使用系统自带的 .NET Framework 4.8 和 C# 5。先退出当前目录中运行的划知，再执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

产物是 `dist\HuaZhi.exe`。加 `-WindowTest` 可用临时配置验证托盘、窗口、安装与回退。`-Preview .\bin\preview` 用合成内容生成预览。上述测试不访问真实模型或截取桌面。

`-Live`、`-Concepts`、`-Terms`、`-Web` 用于单独的联网测试，会消耗 API 额度。需设置 `HUAZHI_TEST_BASE_URL`、`HUAZHI_TEST_MODEL`、`HUAZHI_TEST_API_KEY`，可选 `HUAZHI_TEST_THINKING=high`。`-Web` 还会访问 Bing。

</details>
