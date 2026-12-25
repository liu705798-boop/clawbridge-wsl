# 龙虾适配 2.1

龙虾适配用于将 Windows 版 CC Switch 中保存的 OpenClaw 供应商配置，按需导入 WSL 中的 OpenClaw。它可以查看目标配置、比较供应商和模型，也可以直接管理 WSL 中的供应商。

## 获取程序

[下载龙虾适配 2.1 Windows x64 便携版](https://github.com/liu705798-boop/clawbridge-wsl/releases/download/v2.1.0/ClawBridge-2.1-Windows-x64.zip) · [查看发布说明和校验值](https://github.com/liu705798-boop/clawbridge-wsl/releases/tag/v2.1.0)

解压 `ClawBridge-2.1-Windows-x64.zip`，双击 `龙虾适配 2.1.exe`。首次使用时请在「环境设置」核对 WSL 发行版、Linux 用户和配置路径，再进入「供应商同步」或「WSL 配置」。

## 主要功能

- 自动发现 WSL 发行版、Linux 用户及常见 OpenClaw 配置路径
- 读取 CC Switch 的 OpenClaw 供应商记录
- 预览并选择要导入的供应商和模型
- 默认隐藏 API Key，支持临时查看
- 在 WSL 配置页直接新增、编辑和删除供应商
- 可修改 API Key、Base URL、API 类型、User-Agent 和模型列表
- 可从 CC Switch 复制默认模型，也可在软件中手动设置默认模型
- 写入前备份，写入前后运行 OpenClaw 校验

## 运行要求

- Windows 10 或 Windows 11 x64
- .NET Framework 4.8 和系统提供的 `winsqlite3.dll`
- 支持 `--cd` 和 `--exec` 的较新 WSL
- WSL 内有 Python 3.8 或更新版本
- 已初始化的 OpenClaw。写入还需要支持 `OPENCLAW_CONFIG_PATH` 和 `config validate` 的 OpenClaw 命令行
- 若要导入供应商，需使用保存了 OpenClaw 供应商记录的 Windows 版 CC Switch

具体说明见 [使用说明](使用说明.txt)。

## 从源码构建

使用 Windows PowerShell 进入源码目录并运行：

```powershell
.\build.cmd
```

构建与离线测试说明见 [构建说明](构建说明.md)。本项目没有 NuGet 依赖。离线测试需要 Windows Python 3.9 或更新版本。

## 安全说明

API Key 会被写入所选 WSL 的 OpenClaw 配置。请只选择你信任的 WSL 发行版、Linux 用户、配置路径和 OpenClaw 命令。不要把 API Key、CC Switch 数据库、`openclaw.json`、备份或本机偏好文件提交到 GitHub。

本程序没有数字签名。导入校验通过不代表在线模型服务一定可用。发布包只包含程序和使用说明，不包含个人配置或密钥。

## 兼容性

目前已在开发用 Windows 电脑的 WSL 环境完成验证，尚未在多种电脑配置上全面测试。不同电脑上的 WSL 版本、OpenClaw 安装方式和配置路径可能需要在「环境设置」中手动选择。

## 许可证

此仓库暂未附带开源许可证。源码的使用、修改和再发布权限以仓库所有者之后添加的许可证为准。
