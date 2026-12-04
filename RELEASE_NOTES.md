# Oxygen Launcher Core 2.3.1

本次集中在**账号体系**、**用户资产保护**与**实例 / Mod 精细管理**，全部为追加能力，既有接口保持兼容，Java 版与基岩版链路继续独立。

## 亮点

### 1. 外置登录完整可用（含 authlib-injector 自动注入）

- 标准 Yggdrasil 协议：`authenticate` / `refresh` / `validate`，适配 LittleSkin、Blessing Skin 等第三方皮肤站，返回统一 `MinecraftAccount`（`IsExternal = true`）。
- 外置账号启动时核心自动下载 `authlib-injector.jar` 并缓存到 `<mc>/Oxygen/authlib-injector/`，在启动计划里追加 `-javaagent:<jar>=<认证基址>`，同时预取认证服务器元数据减少启动期网络请求。
- 用户不需要手动下载注入器、也不需要自己拼 JVM 参数；`config set externalAuthBase <url>` 之后直接登录即可进服。
- `authlibInjectorUrl` 可覆盖元数据地址，留空使用官方 `latest.json`。

### 2. 多账号管理

- `AccountStore` 从单账号升级为账号列表（`{ active, accounts[] }`），旧版 `accounts.json` 首次读取自动迁移。
- 提供 `GetAccounts / SwitchAccount / RemoveAccount / RestoreAccount`；删除当前账号会自动切到下一个。
- `refresh_token` 逐个用 DPAPI（CurrentUser）加密落盘，文件标记为隐藏。

### 3. 用户资产保护

- **完整性校验与修复**：`integrity check|repair` 按版本清单逐文件比对 SHA1，缺失或损坏自动重下，覆盖 `libraries` / `assets` / 客户端 jar；可在实例设置里独立开关。
- **存档与游戏目录备份**：`<gameDir>/Oxygen/backup/world/<版本>/saves.zip` 与 `.../game/<版本>/game.zip`，可选把版本设置（版本 JSON / `instance.json` / 全局配置）一并打包。
- **增量备份 + 链式恢复**：每份备份记录文件 SHA1 与 `base` 指向上一份，未变化文件不重复压缩，恢复时按链自动展开。
- **恢复绝不覆盖**：世界 → `WorldA.backup1`，游戏目录 → `<目录名>.backup1`，备份文件自身 → `saves.backup1.zip`，序号递增。
- **实例导出 / 导入**：实例整体打包为 zip（`instance.json` / `mods` / `config` / `saves` / `resourcepacks`，跳过 `logs` 与 `instance.lock`）；导入先解到临时目录校验，再整体移入，绝不覆盖已有实例。

### 4. 启动可靠性

- **启动日志落盘**：运行时实时写 `game-*.log`，并额外落盘结构化 `launch-*.json`（版本、账号、Java、内存、完整命令行，退出后补全退出码与诊断结论），可列举 / 回放 / 清理，自动只保留最近 50 条。
- **下载断点续传**：失败不再删除 `.part`，下次（含程序重启后）按已有长度发 `Range` 续传；分块并发模式把已完成块记录在 `.partstate`，跨会话跳过已完成块；仅校验失败才清空重来。
- **缺失前置循环检测**：前置补全改为多轮循环，每轮下载后重新扫描 `mods`，把新出现的缺失并入下一轮；已尝试过的 ModId 不再重试，最多 6 轮自动终止，前置互指不会死循环。
- **模组更新只提示**：启动前输出更新报告，不自动替换文件；`modUpdatePrompt` / `skipModUpdatePrompt` 控制是否询问与「不再询问」。

### 5. 服务器管理

- `servers.dat` 读写（NBT，与游戏内列表完全兼容）：添加 / 删除 / 重命名 / 图标，批量并发 ping 查看多服务器状态。
- **基岩版 RakNet ping**：UDP Unconnected Ping / Pong，返回在线人数、延迟、版本、MOTD；支持 `主机`、`主机:端口`、`[IPv6]:端口`，批量查询并发且顺序与输入一致，离线服务器返回 `Online = false` 而不抛异常。
- **基岩版服务器列表持久化**：`<bedrock>/servers.json`，`bedrock servers list|add|remove|rename|ping`，可直接批量 ping 已保存服务器并保留显示名称。

### 6. 实例与 Mod 精细管理

- **实例回收站**：`instance delete` 默认把实例移入 `<mc>/Oxygen/trash/<id>-<时间>`，保留完整目录与 `instance.json`；`instance trash list|restore|empty|purge` 支持列出 / 还原 / 清空 / 按天数清理，还原时自动处理重名序号；只有 `--permanent` 才真正永久删除。
- **实例重命名**：补全 CLI `instance rename <id> <新名称>`。
- **Mod 启用 / 禁用**：`mod list|enable|disable|enable-all|disable-all`，通过 `.jar` ↔ `.jar.disabled` 改名实现，不引入额外状态文件，与 Mod 预校验、内存建议、游戏加载天然兼容。
- **基岩版多账号**：与 Java 版一致采用 `{ active, accounts[] }` 结构（`auth/accounts.json`），`bedrock accounts list|switch|remove|clear`，旧版单账号文件首次读取自动迁移，`refresh_token` 仍用 DPAPI 加密。
- **整合包反向导出**：`instance export-mrpack <id>` 生成标准 Modrinth 整合包 `.mrpack`（`modrinth.index.json` + `overrides/`）；mods 中文件先按 SHA1 反查 Modrinth，命中只记录下载地址与哈希，未命中连同 `config` / `resourcepacks` / `shaderpacks` 打进 `overrides`，可直接分享给他人安装。
- **英文 README**：新增 `README.en.md`，与中文文档逐段对应。

## CLI 新增

```powershell
Oxygen.Cli login --external Steve --password xxx --auth-base https://littleskin.cn/api/yggdrasil
Oxygen.Cli accounts list|switch|remove
Oxygen.Cli authlib [--force]
Oxygen.Cli config set authlibInjectorUrl https://example.com/latest.json
Oxygen.Cli integrity check|repair 1.20.1
Oxygen.Cli backup world|game|list|restore|delete
Oxygen.Cli server list|add|remove|rename|ping
Oxygen.Cli mod-update check|install-deps
Oxygen.Cli instance export|import
Oxygen.Cli launch-log list|show|prune
Oxygen.Cli bedrock ping play.example.com 1.2.3.4:19132
Oxygen.Cli instance rename|delete [--permanent]
Oxygen.Cli instance trash list|restore|empty|purge
Oxygen.Cli instance export-mrpack 1.20.1-survival D:\packs\survival.mrpack
Oxygen.Cli mod list|enable|disable|enable-all|disable-all
Oxygen.Cli bedrock accounts list|switch|remove|clear
Oxygen.Cli bedrock servers list|add|remove|rename|ping
```

## 说明

- 核心仍不硬编码任何密钥：CurseForge API Key 只从配置或环境变量读取，微软登录只用公开 `client_id`，用户令牌运行时产生。
- 除 `client_id` / 第三方 API Key / 用户 token 外，清单与加载器地址全部由核心内置，用户无需填写。