# Mac App Store 发布

Mac Catalyst Release 默认 `MacDistributionChannel=AppStore`，Debug 默认 `Direct`。
官网分发脚本 `scripts/build-macos-pkg.sh` 显式使用 `Direct`，不可用于商店提审。
渠道策略由宿主提供给共享 UI 和业务服务；商店版禁止网页支付及官网更新。

## 部署顺序

1. 部署 Server.NetCore 的 `POST /api/Watermark/Login`、`POST /api/Watermark/DeleteAccount`。
   原 GET 接口保留给旧客户端，新客户端不会回退到 GET。
2. 先部署 Server.NetCore 的 `WebsiteLogin`、`WebsiteLogout`、`WebsiteCreateOrder`、`WebsiteQueryOrder`，再部署 Watermark.Web 的官网账号和支付页面。
   公共入口必须为 HTTPS，Caddy 的 `/account/*` 保持由 Web 容器处理。
   登录票据为随机、单次使用，60 秒失效；只保存在 Web 进程内存中，重启后失效。
   多 Web 实例需粘性路由或先改用支持原子兑换的共享存储，不能直接随机分流。
   浏览器兑换票据后建立 HttpOnly、Secure、SameSite=Strict 的 30 分钟会话。
   现有账号的密码表示实际为 Base64，并非 MD5 或加密；仅通过 HTTPS POST 请求体传输，不进入跳转 URL、Cookie 或票据存储。后端密码存储升级须另行迁移，不把 Base64 当作安全保护。
   官网支持独立登录和支付宝会员购买（8/18/28 元，不自动续费）。短时后端凭证通过服务端加密签名的 HttpOnly Cookie 保存，不暴露给 JavaScript；请求通过同源 Origin 检查。
   后端按账号限制每 5 分钟 10 次登录尝试；Web 按连接 IP 限制每分钟 60 次。反向代理多用户可能共享 IP，不信任未经配置的 X-Forwarded-For。
   后端会话同样仅保存在进程内存，30 分钟到期；重启需重新登录。多后端实例也需粘性路由或共享会话存储。
   套餐价格和会员归属由后端确定，查询检查订单归属；支付宝验签/主动查询、金额与 AppId 校验及数据库事务负责开通，浏览器不能传入“已支付”状态。
   部署后必须用真实账号验证登录及一笔支付的回调、金额、重复回调和跨账号拒绝；本地自动测试不替代线上支付宝验证。
3. 确认以上服务上线，再发布客户端。旧服务未部署时登录/官网衔接会失败，不做不安全回退。

## 构建商店包

使用 MacAppStore 发布配置，并从钥匙串提供真实的商店证书和 provisioning profile：

```sh
dotnet publish Watermark.Andorid/Watermark.Andorid.csproj \
  -f net8.0-maccatalyst -c Release -p:PublishProfile=MacAppStore \
  -p:MacDistributionChannel=AppStore \
  '-p:CodesignKey=Apple Distribution: YOUR NAME (TEAMID)' \
  '-p:CodesignProvision=YOUR MAC APP STORE PROFILE' \
  '-p:PackageSigningKey=3rd Party Mac Developer Installer: YOUR NAME (TEAMID)'
```

提审前核对 ApplicationDisplayVersion / ApplicationVersion 与 App Store Connect，使用全新输出构建。
通过 TestFlight 验证 Apple Silicon 冷启动、离线启动、导入、导出、官网会话和商店更新跳转。
隐藏会员购买入口和提供官网账号入口并不构成外部支付资格；官网落地页及账号权益仍需按发行地区审核要求评估。

## 隐私权限与 5.1.1 用途说明

Mac 端通过 `WMMauiPhotoPicker` / `ClientInstance` 的系统文件选择器导入照片、字体和模板，通过 `WMLocalExportSink` 将处理结果写入所选文件夹。它不拍照、录音、请求设备定位，也不直接读写系统照片图库；照片文件自带的 EXIF GPS 信息不需要设备定位权限。

因此 Mac 的 Info.plist 不声明相机、麦克风、定位或照片图库用途说明，沙盒也不申请照片图库、音乐或影片目录的访问权限。文档、下载、桌面及云盘的说明应对应选择素材、制作水印相框和导出图片的实际用途，不得恢复 MAUI 示例中的占位文案。此配置仅影响 Mac Catalyst。

`MacAppStore` 配置使用 `MtouchLink=SdkOnly`，裁剪未使用的平台和 MAUI API；上传前检查最终签名包中的 Info.plist 和沙盒权限，不能只检查源码。若后续增加拍照等功能，必须同时实现对应入口、按需请求权限并提供说明具体用途和示例的本地化文案。

## Transporter 91109：包内文件带 quarantine 属性

签名校验通过并不代表包内资源没有 `com.apple.quarantine`。官网下载、拖入的素材可能携带该属性，复制资源时会传入 `.app`，Apple 会在上传后的处理阶段拒绝整个包。

`MacAppStore` 发布配置在 `_CodesignAppBundle` 前仅清理构建产物中的 quarantine 元数据，再使用正式商店证书签名。打包后还需用 `pkgutil --expand-full` 解包，确认所有 Payload 文件均不含 quarantine，并对解出的 `.app` 再做 `codesign --verify --deep --strict`。

若 Apple 的构建上传状态为 Failed，可修复后沿用同一构建号重新上传；不能把 Transporter 的 `UPLOAD SUCCEEDED` 当成 Apple 已处理成功。
