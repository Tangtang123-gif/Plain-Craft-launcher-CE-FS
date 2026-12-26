# 如何为 PCL CE FS 做贡献

欢迎参与 **PCL CE FS** 的开发与维护。  
FS 是一个基于 PCL CE 2.15.0 的社区修改版，以**稳定性、Bug 修复和社区协作**为主，不追求功能堆砌。  
本项目由不带薪志愿者维护，无固定更新周期。

## 开始之前

- 先看 [Issues](https://github.com/Tangtang123-gif/Plain-Craft-launcher-CE-FS/issues) 有没有能参与的任务。
- 想加功能，请先开 **新功能提案** Issue，经过初筛与社区投票/优先级评估后再动手。
- 提交前先搜一下是否已有相同 Issue/PR。

## 报告问题

1. 使用对应的 Issue 模板（启动器 Bug / MC 崩溃 / 新功能提案 / 优化建议）。
2. 填清楚**严重程度 / 优先级**。
3. 提供：
   - 版本号（如 `2.15.0-FS`）；
   - 复现步骤；
   - 实际结果 vs 期望结果；
   - 日志/崩溃报告/截图（MC 崩溃必须附崩溃报告或日志）。
4. 若其他启动器（如 HMCL）也无法启动，通常是实例/环境问题，请不要当启动器 Bug 提交。

## 提交代码

1. Fork 本仓库并克隆：

   ```bash
   git clone https://github.com/Tangtang123-gif/Plain-Craft-launcher-CE-FS.git
   ```

2. 创建分支：

   ```bash
   git checkout -b feat/your-feat-name
   # 或
   git checkout -b fix/issue-number-desc
   ```

3. 遵循项目现有代码风格，别整文件重写。
4. 提交信息遵循 Angular 规范：

   ```bash
   git commit -m "<type>(scope): <subject>"
   ```

5. 推送到你的 Fork：

   ```bash
   git push origin your-branch
   ```

6. 创建 Pull Request：
   - 目标分支：`Dev`（正式版合入 `Master`）；
   - 描述写清改动、关联 Issue（如 `Fixes #4066`）；
   - 大改动先开 Issue/提案，小改动可直接 PR。

## 开发规范

### 测试要求

- 提交前必须**本地编译通过**。
- 改了核心逻辑/解析/网络/UI，请实际点一遍或跑相关测试。
- 涉及 UI 的改动尽量附截图或说明验证方式。
- 不要提交未验证、半成品或临时调试代码。

### Commit 规范（Angular）

```text
<type>(scope?): <subject>

<body>

<footer>
```

- 提交信息不超过 100 字符。
- 必须包含 `type` + `subject`，`scope` 可选。
- 主题用命令式现在时：`改变`，不是`已改变`/`改变了`。
- 英文首字母不大写，末尾不加句号。
- `type` 取值：
  - `build`：构建系统/外部依赖
  - `chore`：非业务性代码/配置
  - `ci`：CI 配置/脚本
  - `docs`：文档
  - `feat`：新特性
  - `fix`：修复 bug
  - `perf`：性能优化
  - `refactor`：重构
  - `style`：格式/空格等
  - `test`：测试
- 页脚引用 Issue：

  ```text
  Closes #4066
  # 多个：
  Closes #4066, #3609
  ```

- 破坏性修改以 `BREAKING CHANGE:` 开头。

### 上游同步

- 从 CE 上游移植修复时，请注明来源（如 `sync: ... from CE #xxxx`）。
- 如有原始贡献者，用 `Co-authored-by:` 标注。
- 只同步**非限制类、已验证**的修复，别整包吞。

## 语言文件（i18n）

本项目通过 `PCL.Core/App/Localization/Languages/*.xaml` 存放本地化文本，`zh-CN.xaml` 为兜底语言。

- 新增文本在对应语言文件加键值：

  ```xml
  <sys:String x:Key="Tools.YourTool.YourStringKey">你的字符串内容</sys:String>
  ```

- XAML 中用 `{DynamicResource 键名}`：

  ```xml
  <TextBlock Text="{DynamicResource Setup.GitClone.SavePath}" />
  ```

- C# 中用 `Lang.Text("键名")`，带参用 `{0}`：

  ```csharp
  Lang.Text("Setup.GitClone.Egg")
  ```

- `+` 拼接要写在 `Lang.Text()` 外。
- 后台线程不要直接调 `Lang.Text`，传回 UI 线程再格式化。
- XAML 注释只能用 `<!-- -->`，注释内容不能出现连续 `--`。

## 社区协作

- 功能建议：初筛 → 社区投票/优先级评估 → 按版本排期，不保证全部实现。
- 维护者为志愿者，催促、质问或类似行为可能导致 Issue/PR 被关闭。
- 修改前请确认许可证与《合理使用指南》：保留龙猫署名/赞助链接、公开源码、正版劝导、蓝色主色相，不做与赞助解锁类似的主题/功能。
- 不提交绕过正版/非法代理/私服相关的内容。

---

感谢参与 PCL CE FS 的维护与测试。稳定优先，慢慢来。