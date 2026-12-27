# Codex 临时文件管理器

Windows x64 单文件程序，用本机 .NET Framework 4.8 和 PowerShell 构建。

```powershell
& .\build.ps1 -OutFile "$PWD\build\CodexTemp.exe"
```

双击打开日常清理、历史排查和删除历史。按 F5 重新读盘。历史候选需用户核实，永久删除还需输入确认文字。命令行仅登记清单。

日常列表只显示仍可清理的文件。已处理文件、空轮次和空分组自动隐藏，不改原始记录和轮次编号。未核实或暂时无法处理的项目可通过“查看提示”查询。

本机配置位于 `%USERPROFILE%\Documents\Codex\临时文件记录`。工具、记录、暂存、删除历史各自独立。启用时间和项目映射仅保存在本机。构建输出不会覆盖旧文件。

```powershell
# 在当前 Codex 用户轮次结束前，按实际情况二选一。
$登记器 = Join-Path $env:USERPROFILE 'Documents\Codex\临时文件记录\工具\CodexTemp.exe'
& $登记器 record --empty | Out-String
& $登记器 record --purpose '临时预览' --file 'D:\CodexTemp\preview.png' | Out-String
```

清单按对话 ID 和轮次 ID 去重。只有收到匹配的正常完成事件才归档。取消不编号，缺少清单显示“未核实”。旧文件只读排查，不按文件名推断是否可清理。
