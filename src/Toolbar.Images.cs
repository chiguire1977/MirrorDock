using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ScrcpyToolbar
{
    partial class ToolbarForm
    {
        // ---------------- 图片互传（v17） ----------------
        // 安卓剪贴板只能放文字，adb 无法把图片放进手机剪贴板，也读不到手机剪贴板里的图片；
        // 所以：电脑 → 手机 = 推送到手机相册 Pictures/Scrcpy 并通知相册刷新（聊天里从相册选最新一张）；
        //       手机 → 电脑 = 取手机上最新的一张图片，放进电脑剪贴板（图片 + 文件两种格式）。

        static bool IsImageFile(string path)
        {
            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            return Array.IndexOf(ImageExts, ext) >= 0;
        }

        void UpdateClipState()
        {
            bool img = false;
            try
            {
                if (!Clipboard.ContainsText())
                {
                    bool fromPhone = false;                    // 本程序刚从手机复制来的图：Ctrl+V 不再发回手机
                    if (Clipboard.ContainsFileDropList())
                    {
                        string mine = Path.Combine(Path.GetTempPath(), "ScrcpyToolbar");
                        foreach (string f in Clipboard.GetFileDropList())
                        {
                            if (f.StartsWith(mine, StringComparison.OrdinalIgnoreCase)) fromPhone = true;
                            else if (IsImageFile(f)) img = true;
                        }
                    }
                    if (!img && !fromPhone && Clipboard.ContainsImage()) img = true;
                }
            }
            catch { }                                          // 剪贴板被别的程序占用：保持“不拦截”
            clipHasImageOnly = img;
        }

        // 运行 adb（带设备地址），返回退出码；超时返回 -1
        int RunAdb(string args, int timeoutMs, out string output)
        {
            return Host.Run((adbSerial != null ? "-s " + adbSerial + " " : "") + args, timeoutMs, out output);
        }

        async void Screenshot()
        {
            if (imageBusy) { ShowBarTip("正在传图，请稍候"); return; }
            imageBusy = true;
            try
            {
                string file = await System.Threading.Tasks.Task.Run(delegate
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "scrcpy");
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png");
                    string message;
                    using (var data = new MemoryStream())
                    {
                        int rc = Host.Run((adbSerial == null ? "" : "-s " + adbSerial + " ") + "exec-out screencap -p",
                                          15000, out message, CancellationToken.None, null, data);
                        if (rc != 0 || data.Length < 30) throw new IOException("手机无响应或不支持截图");
                        data.Position = 0;
                        using (Image img = Image.FromStream(data,false,true))
                            if (img.RawFormat.Guid != System.Drawing.Imaging.ImageFormat.Png.Guid) throw new IOException("图片异常");
                        File.WriteAllBytes(path, data.ToArray());
                    }
                    return path;
                });
                ShowBarTip("截图已保存：" + file);
            }
            catch (Exception ex) { ShowBarTip("截图失败：" + ex.Message); }
            finally { imageBusy = false; }
        }

        static string FirstLine(string text)
        {
            foreach (string l in (text ?? "").Split('\n')) { string t = l.Trim(); if (t.Length > 0) return t.Length > 60 ? t.Substring(0, 60) + "…" : t; }
            return "";
        }

        // 电脑 → 手机：剪贴板里的图片（截图 / 网页图片）或复制的图片文件，推送到手机 Pictures/Scrcpy
        void SendClipboardImageToPhone()
        {
            if (imageBusy) { ShowBarTip("上一张图片还在传，请稍等"); return; }
            uint seq = Native.GetClipboardSequenceNumber();
            if (seq != 0 && seq == lastSentClipSeq && unchecked(Environment.TickCount - lastSentTick) < 3000) return;   // 刚发过同一张
            List<string> files = new List<string>();
            List<string> temps = new List<string>();
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    foreach (string f in Clipboard.GetFileDropList()) if (IsImageFile(f) && File.Exists(f)) files.Add(f);
                }
                if (files.Count == 0 && Clipboard.ContainsImage())
                {
                    using (Image img = Clipboard.GetImage())
                    {
                        if (img != null)
                        {
                            string tmp = Path.Combine(Path.GetTempPath(), "scrcpy_clip_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
                            img.Save(tmp, System.Drawing.Imaging.ImageFormat.Png);
                            files.Add(tmp);
                            temps.Add(tmp);
                        }
                    }
                }
            }
            catch (Exception ex) { ShowBarTip("读取电脑剪贴板失败：" + ex.Message); return; }
            if (files.Count == 0) { ShowBarTip("电脑剪贴板里没有图片（先复制一张图片或图片文件）"); return; }

            imageBusy = true;

            ShowBarTip(files.Count == 1 ? "正在把图片发到手机…" : "正在把 " + files.Count + " 张图片发到手机…");
            Thread t = new Thread(delegate()
            {
                int ok = 0; string lastErr = ""; string lastName = null; bool clipSet = false; string clipErr = "";
                try
                {
                    string outp;
                    if (RunAdb("shell mkdir -p /sdcard/Pictures/Scrcpy", 8000, out outp) != 0) throw new IOException(FirstLine(outp));
                    string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                    for (int i = 0; i < files.Count; i++)
                    {
                        // 手机端文件名只用 ASCII，避免中文 / 空格在 shell 与媒体扫描里出问题
                        string name = "scrcpy_" + stamp + (files.Count > 1 ? "_" + (i + 1) : "") + Path.GetExtension(files[i]).ToLowerInvariant();
                        string remote = "/sdcard/Pictures/Scrcpy/" + name;
                        int rc = RunAdb("push \"" + files[i] + "\" " + remote, 60000, out outp);
                        if (rc != 0) { lastErr = FirstLine(outp); if (rc < 0) break; continue; }
                        // 通知相册立刻收录（Android 13 的媒体库仍处理这个广播）
                        RunAdb("shell am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d file://" + remote, 8000, out outp);
                        ok++;
                        if (lastName == null || i == 0) lastName = name;   // 剪贴板放第一张
                    }
                    if (lastName != null) clipSet = SetPhoneClipboardImage(lastName,seq,out clipErr);
                }
                catch (Exception ex) { lastErr = ex.Message; }
                finally
                {
                    if (ok == files.Count) { lastSentClipSeq = seq; lastSentTick = Environment.TickCount; }
                    foreach (string tmp in temps) { try { File.Delete(tmp); } catch { } }
                    imageBusy = false;
                }
                if (ok == files.Count && clipSet)
                    BarTipAsync((ok == 1 ? "图片" : ok + " 张图片（剪贴板里是第一张）") + "已放进手机剪贴板：在聊天框长按→粘贴；相册 Pictures/Scrcpy 里也有");
                else if (ok == files.Count)
                    BarTipAsync((ok == 1 ? "图片" : ok + " 张图片") + "已发到手机相册（Pictures/Scrcpy），从相册选最新一张发送" + (clipErr.Length > 0 ? "（未放进手机剪贴板：" + clipErr + "）" : ""));
                else
                    BarTipAsync("发送失败" + (ok > 0 ? "（成功 " + ok + " 张）" : "") + "：" + (lastErr.Length > 0 ? lastErr : "adb 没有响应，检查手机是否已连接"));
            });
            t.IsBackground = true;
            t.Start();
        }

        static string MimeOf(string name)
        {
            switch (Path.GetExtension(name).ToLowerInvariant())
            {
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".gif": return "image/gif";
                case ".webp": return "image/webp";
                case ".bmp": return "image/bmp";
                case ".heic": return "image/heic";
                default: return "image/*";
            }
        }

        // 把手机相册里的这张图放进手机剪贴板（content:// 地址 + 图片类型）。
        // 安卓剪贴板的图片只能由手机端代码设置：同目录 clipimg.dex 推到手机后用 app_process 以 shell 身份运行（scrcpy 自己也这样跑）。
        bool SetPhoneClipboardImage(string name,uint expected,out string err)
        {
            err = "";
            string dex = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "clipimg.dex");
            if (!File.Exists(dex)) { err = "缺少 clipimg.dex"; return false; }
            string outp, id = null;
            // 相册收录是异步的：最多等约 3 秒拿到媒体库 _id
            for (int k = 0; k < 10 && id == null; k++)
            {
                if (RunAdb("shell \"content query --uri content://media/external/images/media --projection _id --where \\\"_display_name='" + name + "'\\\"\"", 8000, out outp) != 0) { err = FirstLine(outp); return false; }
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(outp ?? "", @"_id=(\d+)");
                if (m.Success) id = m.Groups[1].Value; else Thread.Sleep(300);
            }
            if (id == null) { err = "相册还没收录这张图"; return false; }
            if (RunAdb("push \"" + dex + "\" /data/local/tmp/clipimg.dex", 15000, out outp) != 0) { err = "推送 clipimg.dex 失败"; return false; }
            if(!ClipUnchanged(expected,Native.GetClipboardSequenceNumber())){err="电脑剪贴板已更新";return false;}
            RunAdb("shell CLASSPATH=/data/local/tmp/clipimg.dex app_process / ClipImg set content://media/external/images/media/" + id + " " + MimeOf(name), 15000, out outp);
            if ((outp ?? "").IndexOf("OK set", StringComparison.Ordinal) >= 0) return true;
            err = FirstLine(outp);
            if (err.Length == 0) err = "手机端没有响应";
            return false;
        }

        // 手机 → 电脑：取手机上最新的一张图片（截图、相机、保存 / 下载的图），复制到电脑剪贴板
        internal static bool ClipUnchanged(uint start,uint now){return start!=0&&start==now;}

        void CopyLatestPhoneImageToPc()
        {
            if (imageBusy) { ShowBarTip("上一张图片还在传，请稍等"); return; }
            imageBusy = true;
            uint expected=Native.GetClipboardSequenceNumber();
            ShowBarTip("正在取手机最新图片…");
            Thread t = new Thread(delegate()
            {
                string local = null, remote = null, err = "";
                try
                {
                    string outp;
                    // ls -td 把所有参数按修改时间统一排序（最新在前，目录本身不展开）；不存在的目录由 2>/dev/null 忽略
                    string dirs = "/sdcard/Pictures/Screenshots/* /sdcard/DCIM/Screenshots/* /sdcard/DCIM/Camera/* /sdcard/Pictures/* " +
                                  "/sdcard/Pictures/WeiXin/* /sdcard/Download/* /sdcard/Download/WeiXin/* /sdcard/DCIM/*";
                    int rc = RunAdb("shell \"ls -td " + dirs + " 2>/dev/null | head -n 200\"", 10000, out outp);
                    if (rc != 0) err = "取图失败：" + FirstLine(outp);
                    else
                    {
                        foreach (string line in outp.Split('\n'))
                        {
                            string f = line.Trim();
                            if (f.StartsWith("/sdcard/") && IsImageFile(f)) { remote = f; break; }
                        }
                        if (remote == null) err = "手机上没找到图片（截图、相机、Pictures、Download 目录）";
                    }
                    if (remote != null)
                    {
                        string dir = Path.Combine(Path.GetTempPath(), "ScrcpyToolbar");
                        Directory.CreateDirectory(dir);
                        foreach (string old in Directory.GetFiles(dir)) { try { if (File.GetCreationTime(old) < DateTime.Now.AddDays(-1)) File.Delete(old); } catch { } }
                        local = new Storage(adbSerial).Pull(remote,dir,CancellationToken.None);
                    }
                }
                catch (Exception ex) { err = ex.Message; local = null; }
                string localFinal = local, remoteFinal = remote, errFinal = err;
                try
                {
                    if (!IsDisposed) BeginInvoke((MethodInvoker)delegate
                    {
                        imageBusy = false;
                        if (localFinal == null) { ShowBarTip(errFinal); return; }
                        try
                        {
                            DataObject d = new DataObject();
                            StringCollection sc = new StringCollection();
                            sc.Add(localFinal);
                            d.SetFileDropList(sc);                 // 资源管理器里粘贴 = 文件
                            bool asImage = false;
                            try
                            {
                                using (Image src = Image.FromFile(localFinal)) d.SetImage(new Bitmap(src));   // 聊天 / Word 里粘贴 = 图片
                                asImage = true;
                            }
                            catch { }                              // webp / heic 系统解不了：只放文件
                            if(!ClipUnchanged(expected,Native.GetClipboardSequenceNumber())){
                                ShowBarTip("剪贴板已更新，已保留新内容。可从手机相册另存图片。");return;
                            }
                            Clipboard.SetDataObject(d, true, 0, 0);
                            ShowBarTip("已复制到电脑剪贴板：" + Path.GetFileName(remoteFinal) + (asImage ? "" : "（此格式只能作为文件粘贴）"));
                        }
                        catch (Exception ex) { ShowBarTip("写入电脑剪贴板失败：" + ex.Message); }
                    });
                }
                catch { imageBusy = false; }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}