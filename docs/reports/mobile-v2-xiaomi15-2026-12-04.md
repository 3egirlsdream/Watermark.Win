# 移动端 V2 小米 15 实机验收

本轮在小米 15、Android 17（API 37）、ARM64 上使用独立安装的 Release 验收包，原片来自公开摄影样张库和摄影者提供的教程。图库、合成和导出结果以应用内操作和从手机读回的文件为准。

## 星轨空间修复的实机结果

旧包在应用缓存卷实际仍有约 453 GiB 时，将可用空间报为零。主仓提交 `5c3766b` 更新文档所测的共享组件至 `8900476`，按缓存目录所在卷查询容量。新包已从系统相册成功读回 22 张 EOS 30D 连续亮场合成的 3504 × 2336 RGBA PNG，每通道 16 位，文件共 19,559,116 字节，SHA-256 为 `14db3421c9af2fcd069db60232d693ba2f81ed7207130b35378a67a89500e2dd`。同一区域的高通亮度与逐帧最大值参考的相关系数为 1.0000，与任一原始单帧最高为 0.2452。 [相册导出结果](../../artifacts/test-results/mobile-v2-physical-xiaomi15/real-studios/ui/star-png-album-result.png) · [首帧和成片对照](../../artifacts/test-results/mobile-v2-physical-xiaomi15/star-reference/xiaomi15-real-22-comparison.jpg) · [逐帧指标](../../artifacts/test-results/mobile-v2-physical-xiaomi15/star-reference/xiaomi15-real-22.json) · [摄影者原始样包](https://drive.google.com/file/d/1QTR7-UwITiwtpyPRYJOJUyhAZn4HMX1I/view?usp=sharing)

同一合成还通过系统文件选择器写出 3504 × 2336 TIFF，四通道均为 16 位。用 FFmpeg 将相册 PNG 与目录 TIFF 分别完整解码为 RGBA64，两份像素缓冲的 SHA-256 完全一致。 [两种格式的读回对照](../../artifacts/test-results/mobile-v2-physical-xiaomi15/star-reference/xiaomi15-real-22-format-comparison.json)

另一次实机合成把同组 22 张亮场和 5 张暗场分别标记后导出原尺寸 PNG16。与主机同一组素材和设置的全幅 8185344 个像素逐一对照，202 个像素有差异，各 RGB 通道的最大差值都是 16 位范围中的 1，Alpha 完全一致。 [实机和主机逐通道结果](../../artifacts/test-results/mobile-v2-physical-xiaomi15/star-reference/xiaomi15-real-22-and-5.json)

## Android 包与外部 Cube LUT

OpenColorIO 2.5.2 的文件读取器支持 Iridas 和 Resolve 的 `.cube`。轻影在 12 月 4 日的 `49f6fe1a` 提交中接入 `OCIO::FileTransform`，当次更新了 Windows DLL。原 APK 里的两份 Android 适配库仍来自 11 月 23 日的 `2e16a466`。手机报告能力位 `0xFD`，含基础 OCIO 调色能力，缺少轻影用于外部 LUT 的 `0x100`，应用在传入文件前即返回错误。 [OpenColorIO 格式支持表](https://opencolorio.readthedocs.io/en/v2.5.1/guides/using_ocio/using_ocio.html#supported-lut-formats) · [真机错误](../../artifacts/test-results/mobile-v2-physical-xiaomi15/real-closeout/cube-parity/ui/A-historical-fuji-rejection.png) · [构建对照](../../artifacts/test-results/mobile-v2-physical-xiaomi15/cube-parity/summary.md)

主仓提交 `a3faa83` 已将同源重编的 arm64-v8a 和 x86_64 适配库及其校验清单合入本地主分支。更新后，小米 15 的独立验收包成功导入并应用富士官方 33³ ETERNA LUT。同一张公开小米原片、相同尺寸与格式下，开启 LUT 后，1920 × 1440 的 PNG16 有 2,764,800 个像素发生改变。将原有配方在新旧包各导出一次，逐像素完全相同。 [全屏预览与最终成片对照指标](../../artifacts/test-results/mobile-v2-physical-xiaomi15/real-closeout/cube-parity/pixel-metrics.json) · [独立解码复核](../../artifacts/test-results/mobile-v2-physical-xiaomi15/real-closeout/cube-parity/independent-pixels.json)

## 已登记的问题

### iPhone HEIC 可以加入图库，但预览失败并阻断混合批次导出

- **复现数据**　Apple iPhone 12 Pro 的 4032 × 3024、8 位 Display P3 HEIC 原片。原文件在 macOS ImageIO 可完整解码。拍摄时间、机型和文件哈希见[素材清单](../../artifacts/test-results/mobile-v2-physical-xiaomi15/real-inputs/manifest.json)。
- **复现操作**　在 Android 系统选择器绑定测试目录，加入该 HEIC、12 张 RAW 和 1 张富士 JPEG。重开图库，全选 14 项，直接导出原尺寸 JPEG 至系统相册。
- **实际结果**　HEIC 有图库条目和元数据，缩略图为空，单张全屏显示“无法加载预览”。工作台读取该文件时显示“无法读取图片”，14 项均未写出。取消勾选这张 HEIC 后，另外 13 项全部导出并从相册读回。 [图库截图](../../artifacts/test-results/mobile-v2-physical-xiaomi15/real-gallery/ui/18-reopened-all.png) · [全屏错误](../../artifacts/test-results/mobile-v2-physical-xiaomi15/real-gallery/ui/preview-05-Apple-HEIC.png) · [混合批次错误](../../artifacts/test-results/mobile-v2-physical-xiaomi15/real-gallery/ui/28-export-preflight.png) · [13 项成片核对](../../artifacts/test-results/mobile-v2-physical-xiaomi15/real-gallery/readback-metrics.json)
- **影响与状态**　Android 验收包接受 HEIC 扩展名，随包像素解码路径无法读取这张有效原片。问题保持开放，本轮按决定登记。当前可将该 HEIC 从批次中取消勾选，以导出其他照片。 [解码链路和验包记录](../../artifacts/test-results/mobile-v2-physical-xiaomi15/codec-audit/summary.md)
