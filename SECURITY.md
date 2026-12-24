# NightPrint 安全反馈

## 私下报告

请勿在公开 Issue、Pull Request 或讨论中发布未修复漏洞的复现细节、客户文件、身份证件、凭据或未经脱敏的日志。

如果[仓库安全页面](https://github.com/NightShiftDev007/NightPrint/security)提供「Report a vulnerability」，请使用该私密入口。否则请通过维护者公开提供的联系方式私下沟通，也可在 Issue 中仅请求建立私密联系。

请提供「设置 → 关于 NightPrint」里的版本、安装方式、Windows 版本、涉及功能、影响范围和可用示例文件重现的步骤。第三方组件问题也可联系对应项目。NightPrint 独立于上游 PrintPile，报告不会自动转交。

## 分享诊断信息之前

- 从「设置 → 关于 NightPrint → 打开日志目录」查找本机日志。仅分享必要的脱敏片段。日志位置跟随[保存位置](docs/settings.md#数据与历史)。
- 旧版本的队列快照、`.printpile` 任务、历史记录、导出的 CSV、识别文字和可搜索 PDF 都可能包含敏感信息。请勿上传整个保存目录。建议用虚构数据制作样本。
- [AI 访问](docs/settings.md#ai-访问)默认关闭。开启后，同一 Windows 用户下的 MCP 客户端可以读取统计。关闭后无法收回先前已返回的数据。配置截图也可能含安装路径。
- 更换保存位置会保留原目录。清除当前打印历史不会删除源文件、导出文件、旧目录副本或 Windows 打印队列中的任务。

请通过[NightPrint 发布页](https://github.com/NightShiftDev007/NightPrint/releases/latest)获取安装包，并按[校验说明](docs/README.md#校验安装包)核对下载文件。
