# Bring phone conversations to Pebbles

Use the same provider account you used on the phone. You can request and download the export on your PC. A USB cable alone does not sync an app's private history.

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
