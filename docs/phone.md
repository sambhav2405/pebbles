# Bring phone conversations to Pebbles

Use the same provider account you used on the phone. You can request and download the export on your PC. A USB cable alone does not sync an app's private history.

## Android USB companion (v3.6 · Encrypted USB Only)

For full mobile instructions, see **[USER_GUIDE.md](USER_GUIDE.md#4-android-companion-app-v36--encrypted-usb-only)**.

1. Install the Windows app and the generic Pebbles Android APK. Install [Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools) on Windows.
2. In Android developer options, enable USB debugging and leave wireless debugging off. Connect the phone by cable, approve your trusted PC, and open Pebbles on Android.
3. In Windows, open **Settings → Website chats → Pair phone**. If asked, select adb.exe from the extracted Platform-Tools folder.
4. On Android, tap **Confirm PC**, compare the eight digits with the ones Pebbles shows on Windows, press **Pair** and unlock the phone. The APK contains no receiver key. Pairing exchanges public keys over USB. The app sends a fixed test receipt.
5. Use Android Share or paste to queue selected text. Enable Accessibility Auto-Capture only for the apps you want. It works on supported screens that you open and is off for new users.
6. Use **Get new chats** on Windows to import. The running Windows app also checks for new packets about every 45 seconds. **Pause** stops the receiver. **Send to phone** is a separate action for recent non-Personal Windows excerpts.

Use a trusted cable, PC, and phone. The original chats stay in their apps. Encrypted queue files remain on the phone. Moving to a different PC may require re-sharing old text.

### What happens if I plug my phone into somebody else's PC?

Their Pebbles cannot read your chats. Each chat is locked with the key of the one PC you paired, before it is saved for the cable. Another PC has a different key.

For another PC to get chats, all of this must happen on your phone: allow USB debugging for that PC, open Pebbles, press **Pair**, and unlock with your PIN, pattern or fingerprint. The phone says "A different PC wants your chats" and shows that PC's code. After a change of PC, the new one gets only what you collect from then on.

- Android itself asks **Allow USB debugging?** for each new computer. Choose Cancel on a PC that is not yours. A computer you allow there can reach much more than Pebbles, such as your photos and files.
- **PC paired** in the phone app shows the code of your PC. **Remove this PC** stops collecting until you pair again.
- A PC you allowed USB debugging can still delete the waiting locked files, but not read them.

 Pebbles keeps on-device secret filtering and app permissions separate from Android USB debugging permissions.

## USB share counts and the Android viewing window

Open Settings → Website chats → Moved so far on Windows. Today's send total counts distinct chats successfully transferred to the current phone since local midnight. Resending an unchanged chat does not increase it. The pending count includes eligible unsent chats and recently changed chats. Personal chats are excluded, including chats with any Personal messages. A USB push sends up to 40 eligible chat excerpts, with unsent or changed chats first. Sending still uses **Send chats to the phone**.

On Android, open **Laptop** and unlock with the device credential. Each transfer can be viewed for 24 hours from the Windows share time. New transfers preserve recent earlier ones, and duplicates show their newest copy. A pin changes the order without extending the viewing window. Legacy packets use their file timestamp. Expired packets leave the viewer at the next refresh. The Windows originals stay in Pebbles.

The Android sent and unshared figures are from the most recent transfer. A disconnected phone does not see changes made on the computer after that transfer. The Android queue count shows shares still waiting on the phone. Windows shows the queue size at its last USB check.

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
