# 第三方说明

## 本项目许可

萌快网维（MoeQuick NetScan）v1.5.0 的项目自有代码及文档采用 Apache License, Version 2.0（SPDX 标识：`Apache-2.0`），完整条款见 [LICENSE](LICENSE)。第三方软件、数据及其商标仍由各自权利人拥有，并遵循其各自适用的条款；本项目的 Apache-2.0 许可不为第三方内容重新授权。

标准许可文本来源：<https://www.apache.org/licenses/LICENSE-2.0.txt>。

## Wireshark `manuf`：尚未引入的可选外部数据

截至本次 v1.5.0 许可整理，项目尚未引入 Wireshark `manuf` 厂商数据库；本次变更没有下载、复制、内嵌或随附该数据库，也不将其授权归为 Apache-2.0。本节记录候选外部数据的来源和许可边界，不表示已取得数据授权或已随项目分发该数据。

对用户自行提供的可选外部数据保持原格式支持，仅表示文件格式兼容；不等于获得该数据的复制、修改、转换、打包或再分发授权。即使数据可以公开获取，也不能据此认定其采用 Apache-2.0 或允许再分发。外部数据的使用和分发须另行核对所取得具体版本的数据文件、上游声明及相关权利人的适用条款，并保留要求的版权、许可和来源说明；未完成核对前，不应将其纳入项目仓库或发行包。

来源记录（仅提供链接，不随附厂商数据）：

- Wireshark 官方源码仓库：<https://gitlab.com/wireshark/wireshark>。
- Wireshark 官方用户指南，配置文件中的 `manuf` 格式及数据来源说明：<https://www.wireshark.org/docs/wsug_html_chunked/ChAppFilesConfigurationSection.html>（`manuf` 小节）。该指南说明此格式将 MAC 地址前缀映射为厂商名称，并提及 IEEE Registration Authority 数据及 `tshark -G manuf` 导出方式；这些技术说明本身不构成数据再分发授权。

程序另维护少量明确标注为项目补充的地址提示（当前包括 `52:54:00` → `QEMU/KVM virtual NIC`），该提示用于说明常见虚拟化 MAC 前缀，不代表 Wireshark 数据库中的厂商登记记录。

本说明不代替任何第三方的许可条款，也不作出 Wireshark `manuf` 或其上游数据采用某一特定许可证的断言。未来若实际引入第三方数据，应针对所采用的具体来源、版本和分发方式更新本说明。
