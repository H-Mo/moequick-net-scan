# 第三方说明

## 本项目许可

萌快网维（MoeQuick NetScan）v1.5.0 的项目自有代码及文档采用 Apache License, Version 2.0（SPDX 标识：`Apache-2.0`），完整条款见 [LICENSE](LICENSE)。第三方软件、数据及其商标仍由各自权利人拥有，并遵循其各自适用的条款；本项目的 Apache-2.0 许可不为第三方内容重新授权。

标准许可文本来源：<https://www.apache.org/licenses/LICENSE-2.0.txt>。

## Wireshark `manuf` 厂商数据

v1.5.0 及后续便携 ZIP 随附 `mac-vendors.dat`，内容为 Wireshark 原始 `manuf` 数据文件，未转换数据格式。程序只读取地址前缀与厂商简称，用于辅助显示 MAC 厂商；数据库缺失或未匹配时退回显示 MAC 前缀。该第三方数据不属于项目自有代码，不因项目代码采用 Apache-2.0 而重新授权。

该文件保留上游原始文件头和来源说明。本次发布快照头部标记由 TShark `5.1.0rc0-4525-g0477827c` 生成，SHA-256 为 `9E6AE09B79909F9620878EC930E5B186B2EB95439AD7A3E3E1ECDBEE6D3EB01C`。其具体数据再分发条件应以该版本文件、Wireshark 上游声明及相关权利人的适用条款为准；本声明不将厂商数据标注为 Apache-2.0，也不声称对其重新授权。用户自行替换该文件时，应自行确认替换数据的使用和分发权限。

来源记录：

- Wireshark 官方源码仓库：<https://gitlab.com/wireshark/wireshark>。
- Wireshark 官方用户指南，配置文件中的 `manuf` 格式及数据来源说明：<https://www.wireshark.org/docs/wsug_html_chunked/ChAppFilesConfigurationSection.html>（`manuf` 小节）。该指南说明此格式将 MAC 地址前缀映射为厂商名称，并提及 IEEE Registration Authority 数据及 `tshark -G manuf` 导出方式；这些技术说明本身不构成数据再分发授权。

程序另维护少量明确标注为项目补充的地址提示（当前包括 `52:54:00` → `QEMU/KVM virtual NIC`），该提示用于说明常见虚拟化 MAC 前缀，不代表 Wireshark 数据库中的厂商登记记录。

本说明不代替任何第三方的许可条款，也不作出 Wireshark `manuf` 或其上游数据采用某一特定许可证的断言。未来若实际引入第三方数据，应针对所采用的具体来源、版本和分发方式更新本说明。
