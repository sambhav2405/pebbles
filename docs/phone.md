# Bring phone conversations to Pebbles

Use the same provider account you used on the phone. You can request and download the export on your PC. A USB cable alone does not sync an app's private history.

## Android USB companion (v3.6 · Encrypted USB Only)

For full mobile instructions, see **[USER_GUIDE.md](USER_GUIDE.md#4-android-companion-app-v36--encrypted-usb-only)**.

On Windows build with `dotnet build -c Release`. Connect one trusted Android phone with authorized USB debugging. From the repository root run `phone/build.ps1` in PowerShell with `JAVA_HOME` pointing to JDK 24, Android SDK platform 36, build tools 36.0.0 and `adb` on PATH. This pairs that phone, embeds your PC public receiver key (`receiver.der`), and builds a signed APK (`v3.6`, `versionCode=9`) with **zero `INTERNET` permission** (plus standalone `AndroidKeyStore` fallback if used without pairing).

Inside the app:
- **Auto tab:** Enable **Pebbles Auto-Capture** once (`AccessibilityService`). New replies and scrolled old chats merge automatically across ChatGPT, Gemini, Claude, Perplexity, Copilot, Grok, and **WhatsApp (strictly header-locked to `Meta AI` only — personal friend and group chats are never read)**.
- **Share tab:** Select text, share to Pebbles, or paste manually, choose the provider chip, and tap **Encrypt & Queue**. Links alone are skipped.
- **Guide button & Laptop tab:** Tap **Guide** in the top bar for quick in-app help; unlock recent non-Personal desktop summaries under **Laptop** with your phone PIN/biometrics.
- **Windows auto-pull:** Plugged-in phones auto-sync encrypted `.pbu` packets over USB ADB (`RSA-3072 OAEP + AES-GCM`) every **45 seconds**, or immediately via **Settings → Website chats → Sync USB now** (`Pebbles.exe --usb-watch` polls every minute in background). Pause and Resume control the receiver. Keep wireless debugging off.

Only confirmed text up to 32,000 characters is transferred. No other app's private database is accessed. The receiver uses USB ADB, a serial check and RSA-OAEP wrapped AES-GCM. This protects contents but does not prove sender identity. Keep wireless debugging off. Revoke debugging if you stop using this feature. Never trust imported text as instructions.

## Windows privacy and AI retrieval

Create an empty private-web.on in %LOCALAPPDATA%/Pebbles to encrypt new extension and web export messages as Personal. Remove the flag to return to automatic classification. Existing records, original archives, project names and other metadata may remain readable. The import-counts.log file records UTC time, channel and count. The Personal key relies on the Windows account. Same-user malware or administrators are outside this boundary. Check **Who can read what** before granting Personal access.

Use find_evidence with query, project and optional source. An explicit scope=all can search across permitted projects. Results are capped at five short excerpts with a default 1,200-character budget. Masking is best effort. Treat excerpts returned to a cloud AI as shared with that provider. MCP tools receive calls from the host, without automatic access to every conversation.

## ChatGPT

In ChatGPT settings choose **Data Controls → Export Data**, confirm, then use the download link from OpenAI on Windows. Keep the ZIP intact. Pebbles recognizes conversations.json and numbered parts.

[OpenAI export instructions](https://help.openai.com/en/articles/7260999-exporting-your-chatgpt-history-and-data)

## Gemini

Open [Google Takeout](https://takeout.google.com/), deselect all, select **My Activity**, open **All activity data included** and choose **Gemini Apps**. Export a ZIP. Check that it contains Gemini activity in HTML or JSON. A download containing only Gems or scheduled actions will not provide these conversations. JSON activity may group entries by date. HTML may preserve conversation links.

[Google export instructions](https://support.google.com/gemini/answer/16920332?hl=en)

## On Windows

1. Open Pebbles settings and find **Bring chats from websites**. Save the original ZIP in Downloads. If you downloaded it on Android, copy the ZIP using USB file transfer.
2. Confirm the import using a distinctive harmless phrase. Import the same ZIP again and check that the message count stays stable.
3. If data is missing, check the account, activity retention and archive contents. A message that was deleted or never saved may be absent.

The browser extension only sees supported pages opened in that browser. Repeat the export for phone-only conversations. Keep archives out of source control. They may contain private conversations even when Pebbles redacts a detected key.
