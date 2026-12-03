# GitHub 推送、Wiki 与 Release 操作指南

这份文档对应仓库：<https://github.com/Fluctuatehueas/AudioSpecturmLab>

本地仓库已经初始化并完成首次提交，分支为 `main`。下面是从“本地有提交”到“GitHub 上有代码、有 Wiki、有 Release”的完整步骤。

---

## 0. 准备

确认本机已安装：

```bat
git --version
dotnet --list-sdks
```

`dotnet --list-sdks` 应包含 `10.0.x`。打包 exe 需要 .NET 10 SDK。

在项目目录打开命令提示符（cmd）：

```bat
# 注意：本地目录名是 AudioSepctrumLab，GitHub 仓库名是 AudioSpecturmLab，拼写不同。
cd "F:\c#\我的程序\WPF\AudioSepctrumLab"
```

---

## 1. 推送到 GitHub

### 1.1 检查远端

```bat
git remote -v
```

应该看到：

```
origin  https://github.com/Fluctuatehueas/AudioSpecturmLab.git (fetch)
origin  https://github.com/Fluctuatehueas/AudioSpecturmLab.git (push)
```

如果没有，添加：

```bat
git remote add origin https://github.com/Fluctuatehueas/AudioSpecturmLab.git
```

### 1.2 推送

如果 GitHub 上的仓库是**空的**（创建时没有勾选 README / .gitignore / license）：

```bat
git push -u origin main
```

如果创建仓库时勾选了“Add a README file”，远端已经有一个提交，直接推会被拒绝。二选一：

**方案 A（推荐，保留两边内容）**

```bat
git fetch origin
git merge origin/main --allow-unrelated-histories
# 如果 README.md 冲突，保留本地版本后：
git add README.md
git commit -m "merge: 合并远端初始 README"
git push -u origin main
```

**方案 B（仓库是全新的，远端只有自动生成的 README）**

```bat
git push -u origin main --force
```

> `--force` 会覆盖远端历史，只对刚创建、没有协作者的仓库使用。不要在有别人提交的仓库上这么做。

### 1.3 认证

Windows 上通常由 Git Credential Manager 弹出浏览器登录，登录后自动保存凭据。

如果使用 HTTPS + Personal Access Token（PAT）：

1. GitHub → 右上角头像 → **Settings** → **Developer settings** → **Personal access tokens**。
2. 生成一个带 `repo` 权限的 token。
3. 推送时用户名填 GitHub 用户名，密码填 token。

> 不要把 token 写进仓库、脚本或 URL。用 Git Credential Manager 或系统凭据管理器保存。

如果使用 SSH：

```bat
git remote set-url origin git@github.com:Fluctuatehueas/AudioSpecturmLab.git
ssh -T git@github.com
git push -u origin main
```

主仓库和 Wiki 都准备好后，也可以用一个脚本完成推送（前提是 Wiki 已初始化，见第 2 节）：

```bat
scripts\push-to-github.cmd
```

### 1.4 确认推送成功

打开 <https://github.com/Fluctuatehueas/AudioSpecturmLab>，应能看到：

- `README.md` 正常渲染；
- `AudioWPFDemo/`、`WallPaperAudioProcessing/`、`wiki/`、`scripts/`；
- 没有 `bin/`、`obj/`、`.vs/`、`.commonharness/`、`*.user`。

如果误提交了构建产物，先修正 `.gitignore`，再：

```bat
git rm -r --cached AudioWPFDemo/bin AudioWPFDemo/obj
git rm -r --cached WallPaperAudioProcessing/bin WallPaperAudioProcessing/obj
git rm -r --cached .vs
git commit -m "chore: 移除误提交的构建产物"
git push
```

---

## 2. 发布 Wiki

GitHub Wiki 是**独立仓库**：

```
https://github.com/Fluctuatehueas/AudioSpecturmLab.wiki.git
```

它不能凭空 clone，必须先通过网页创建首页。

### 2.1 启用并初始化

1. 打开仓库 → **Settings** → **Features**，确认 **Wikis** 已勾选。
2. 打开仓库顶部的 **Wiki** 标签页。
3. 点击 **Create the first page**。
4. 标题填 `Home`，内容随便写一行（例如“初始化”），点 **Save Page**。

### 2.2 一键同步

本仓库的 `wiki/` 目录是 Wiki 的源文件。运行：

```bat
scripts\publish-wiki.cmd
```

脚本会：

1. 把 wiki 仓库 clone 到临时目录；
2. 复制 `wiki/*.md`；
3. 提交并推送。

如果提示认证失败，按 1.3 的方式配置凭据。

### 2.3 手动同步

```bat
git clone https://github.com/Fluctuatehueas/AudioSpecturmLab.wiki.git ..\AudioSpecturmLab.wiki
copy /Y .\wiki\*.md ..\AudioSpecturmLab.wiki\
cd /d ..\AudioSpecturmLab.wiki
git add .
git commit -m "docs: update wiki"
git push origin HEAD
```

之后打开 <https://github.com/Fluctuatehueas/AudioSpecturmLab/wiki> 检查：

- 首页显示项目介绍；
- 侧边栏出现所有页面；
- 页面之间的链接可以跳转；
- 中文标题正常显示。

> 注意：`wiki/` 是源文件，修改后必须再跑一次同步脚本，网页才会更新。

### 2.4 Wiki 同步失败时

先单独测试 Wiki 仓库是否真的存在：

```bat
git ls-remote https://github.com/Fluctuatehueas/AudioSpecturmLab.wiki.git
```

按结果处理：

| 输出 | 原因 | 处理 |
| --- | --- | --- |
| `Repository not found` / `404` | Wiki 还没有第一页，仓库不存在 | 回到 2.1，在 Wiki 标签页创建 `Home` 页并保存 |
| 提示输入用户名 / 密码，或 `Authentication failed` | 命令行 Git 没有凭据 | 先手动 `git push` 一次主仓库触发登录；或配置 PAT |
| 能列出 `refs/heads/...` | Wiki 仓库正常 | 直接运行 `publish-wiki.cmd`，它会打印具体失败步骤 |

如果脚本仍然失败，把它的完整输出发出来；脚本会先探测 Wiki 地址，再克隆、复制、提交、推送，能定位到具体哪一步。

---

## 3. 打包并发布 exe

### 3.1 一键打包

```bat
scripts\publish-release.cmd 1.0.0
```

产物在 `artifacts/release/`：

```
AudioSpectrumLab-v1.0.0-win-x64-self-contained.zip
AudioSpectrumLab-v1.0.0-win-x64-framework-dependent.zip
SHA256SUMS.txt
```

- **self-contained**：自带 .NET 运行时，用户解压即用，约 100–150 MB。
- **framework-dependent**：几 MB，用户需要安装 .NET 10 Desktop Runtime。

### 3.2 手动打包

```bat
rem 自包含单文件
dotnet publish AudioWPFDemo/AudioDemo.WPF.csproj -c Release -r win-x64 ^
  --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true ^
  -p:Version=1.0.0 ^
  -o artifacts/win-x64-self-contained

rem 依赖运行时
dotnet publish AudioWPFDemo/AudioDemo.WPF.csproj -c Release -r win-x64 ^
  --self-contained false ^
  -p:PublishSingleFile=true ^
  -p:Version=1.0.0 ^
  -o artifacts/win-x64-framework-dependent
```

压缩（Windows 10/11 自带 `tar`）：

```bat
if not exist artifacts\release mkdir artifacts\release

tar -a -c -f artifacts\release\AudioSpectrumLab-v1.0.0-win-x64-self-contained.zip -C artifacts\win-x64-self-contained .
tar -a -c -f artifacts\release\AudioSpectrumLab-v1.0.0-win-x64-framework-dependent.zip -C artifacts\win-x64-framework-dependent .
```

> **不要**对 WPF 使用 `PublishTrimmed=true`。裁剪会破坏 XAML 与反射，运行时会崩溃。

### 3.3 打 tag 并推送

```bat
git add .
git commit -m "release: v1.0.0"
git tag v1.0.0
git push origin main
git push origin v1.0.0
```

### 3.4 在网页创建 Release

1. 打开仓库 → 右侧 **Releases** → **Draft a new release**。
2. **Choose a tag** 选 `v1.0.0`。
3. **Release title** 填 `Audio Spectrum Lab v1.0.0`。
4. 说明里写清：
   - 两个包的区别；
   - 系统要求（Windows 10/11 x64）；
   - 自包含版无需运行时，轻量版需要 .NET 10 Desktop Runtime；
   - SHA256 校验方法；
   - SmartScreen 提示的处理。
5. 把两个 zip 和 `SHA256SUMS.txt` 拖入 **Attach binaries**。
6. 点 **Publish release**。

### 3.5 用 GitHub CLI（可选）

```bat
gh release create v1.0.0 `
  .\artifacts\release\*.zip `
  .\artifacts\release\SHA256SUMS.txt `
  --title "Audio Spectrum Lab v1.0.0" `
  --generate-notes
```

`gh` 未登录时先运行 `gh auth login`。

### 3.6 验证发布

1. 在 Release 页面下载两个 zip。
2. 解压，双击 `AudioSpectrumLab.exe`。
3. 用 `SHA256SUMS.txt` 校验：

   ```bat
   certutil -hashfile AudioSpectrumLab-v1.0.0-win-x64-self-contained.zip SHA256
   ```

4. 换一台没有装 .NET 10 的 Windows 机器测试自包含版。

---

## 4. 更新界面截图

README 中已引用 `docs/images/` 下的两张图：

- `screenshot.png`：主窗口截图。
- `motion.gif`：律动预览（1000px 宽、12 fps，约 4 MB，避免 README 加载过慢）。

需要更新时，替换这两个文件后提交：

```bat
git add docs/images
git commit -m "docs: 更新界面截图"
git push
```

压缩 GIF 的命令（需要 ffmpeg）：

```bat
ffmpeg -y -i input.gif -vf "fps=12,scale=1000:-1:flags=lanczos,split[s0][s1];[s0]palettegen=max_colors=192[p];[s1][p]paletteuse=dither=bayer:bayer_scale=5" docs\images\motion.gif
```

---

## 5. 日常更新流程

```bat
rem 1. 改代码 / 文档
git status
git add .
git commit -m "feat: ..."

rem 2. 推送
git push

rem 3. 如果改了 wiki\：
scripts\publish-wiki.cmd

rem 4. 发新版本：
scripts\publish-release.cmd 1.1.0
git tag v1.1.0
git push origin main --tags
rem 然后在 GitHub 创建 Release、上传 zip
```

---

## 6. 检查清单

推送前：

- [ ] `git status` 里没有 `bin/`、`obj/`、`.vs/`、`.commonharness/`、`*.user`
- [ ] 没有 token、密码、本地绝对路径等敏感信息
- [ ] `README.md` 和 `README.en.md` 链接可点
- [ ] `wiki/` 页面齐全

发布前：

- [ ] `dotnet build AudioWPFDemo.slnx -c Release` 通过
- [ ] 两个 zip 都能解压运行
- [ ] 自包含版在没装 .NET 的机器上测试过
- [ ] Release 说明写清了系统要求与校验方式
- [ ] tag 与 csproj 里的 `<Version>` 一致

Wiki 发布后：

- [ ] 首页、侧边栏、8 个页面都能打开
- [ ] 页面间链接没有 404
- [ ] 仓库主页的 Wiki 链接可跳转
