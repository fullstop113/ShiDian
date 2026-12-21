# 参与开发

欢迎先提交 Issue 说明使用场景。请使用虚构日程复现问题，并注明 Windows 版本、缩放比例和时点版本。涉及安全问题时请参阅 [安全反馈](SECURITY.md)。

在 Windows 的 PowerShell 中运行下面的命令。测试会短暂显示窗口，请在已解锁的桌面运行。模型调用采用模拟响应，无需密钥。

~~~powershell
.\src\build.ps1
.\src\build.ps1 -Test
~~~

提交改动时请附测试结果和必要的界面截图。请勿提交本地日程、密钥、生成的图标、安装包或可执行文件。参阅[开发指南](src/README.md)。
