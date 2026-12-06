using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;

[assembly: AssemblyTitle("PassSec — Kho Mật Khẩu AES-256")]
[assembly: AssemblyDescription("Két sắt mã hóa AES-256 2 ngăn khóa, DirectX GPU Native Zero-Disk RAM Viewer")]
[assembly: AssemblyCompany("PassSec Security")]
[assembly: AssemblyProduct("PassSec")]
[assembly: AssemblyVersion("5.0.0.0")]
[assembly: AssemblyFileVersion("5.0.0.0")]

namespace PassSec
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        private const int SW_RESTORE = 9;

        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length >= 2 && string.Equals(args[0], "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                return RunSelfTest(args[1]);
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string mutexId = BuildMutexId(baseDir);

            bool createdNew;
            using (var mutex = new Mutex(true, mutexId, out createdNew))
            {
                if (!createdNew)
                {
                    BringExistingInstanceToFront();
                    return 0;
                }

                var app = new Application
                {
                    ShutdownMode = ShutdownMode.OnMainWindowClose
                };
                var mainWin = new MainWindow(baseDir);
                app.MainWindow = mainWin;
                app.Run(mainWin);
                return 0;
            }
        }

        private static string BuildMutexId(string baseDir)
        {
            string norm = Path.GetFullPath(baseDir).TrimEnd('\\', '/').ToLowerInvariant();
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(norm));
                var sb = new StringBuilder("Local\\PassSec_");
                for (int i = 0; i < 8; i++)
                    sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static void BringExistingInstanceToFront()
        {
            try
            {
                Process current = Process.GetCurrentProcess();
                string exePath = current.MainModule.FileName;
                foreach (Process p in Process.GetProcessesByName(current.ProcessName))
                {
                    if (p.Id == current.Id) continue;
                    try
                    {
                        if (string.Equals(p.MainModule.FileName, exePath, StringComparison.OrdinalIgnoreCase) &&
                            p.MainWindowHandle != IntPtr.Zero)
                        {
                            ShowWindow(p.MainWindowHandle, SW_RESTORE);
                            SetForegroundWindow(p.MainWindowHandle);
                            break;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static byte[] CreateRichTabAlignedDocxBytes()
        {
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true, Encoding.UTF8))
                {
                    WriteZipUtf8(zip, "[Content_Types].xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                        "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
                        "<Override PartName=\"/word/settings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml\"/>" +
                        "</Types>");

                    WriteZipUtf8(zip, "_rels/.rels",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
                        "</Relationships>");

                    WriteZipUtf8(zip, "word/settings.xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<w:settings xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
                        "<w:defaultTabStop w:val=\"720\"/>" +
                        "</w:settings>");

                    // Custom tab stops at 3600 twips (240 DIPs) and 7200 twips (480 DIPs)
                    WriteZipUtf8(zip, "word/document.xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
                        "<w:body>" +
                        "<w:p><w:pPr><w:tabs><w:tab w:val=\"left\" w:pos=\"3600\"/><w:tab w:val=\"left\" w:pos=\"7200\"/></w:tabs></w:pPr>" +
                        "<w:r><w:rPr><w:b/><w:color w:val=\"1D4ED8\"/></w:rPr><w:t>VCB</w:t></w:r>" +
                        "<w:r><w:tab/><w:t>demo01_vcb</w:t></w:r>" +
                        "<w:r><w:tab/><w:t>VcbSecret#2026</w:t></w:r></w:p>" +

                        "<w:p><w:pPr><w:tabs><w:tab w:val=\"left\" w:pos=\"3600\"/><w:tab w:val=\"left\" w:pos=\"7200\"/></w:tabs></w:pPr>" +
                        "<w:r><w:rPr><w:b/></w:rPr><w:t>Techcombank Doanh Nghiep</w:t></w:r>" +
                        "<w:r><w:tab/><w:t>admin_corp_vn</w:t></w:r>" +
                        "<w:r><w:tab/><w:t>PassTCB_UltraSecret#999</w:t></w:r></w:p>" +

                        "<w:tbl><w:tblGrid><w:gridCol w:w=\"4000\"/><w:gridCol w:w=\"5000\"/></w:tblGrid><w:tr>" +
                        "<w:tc><w:p><w:r><w:t>Binance</w:t></w:r></w:p></w:tc>" +
                        "<w:tc><w:p><w:r><w:t>2FA_Key_XY99</w:t></w:r></w:p></w:tc>" +
                        "</w:tr></w:tbl>" +
                        "<w:sdt><w:sdtContent><w:p><w:ins><w:r><w:t>SDT_INS_OK</w:t></w:r></w:ins><w:del><w:r><w:delText>DELETED_SECRET</w:delText></w:r></w:del></w:p></w:sdtContent></w:sdt>" +
                        "</w:body></w:document>");
                }
                return ms.ToArray();
            }
        }

        private static void WriteZipUtf8(ZipArchive zip, string entryName, string content)
        {
            ZipArchiveEntry e = zip.CreateEntry(entryName);
            byte[] b = Encoding.UTF8.GetBytes(content);
            using (Stream s = e.Open())
            {
                s.Write(b, 0, b.Length);
            }
        }

        private static void PumpWpfDispatcher()
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
        }

        private static int RunSelfTest(string workDir)
        {
            string logPath = Path.Combine(workDir, "selftest.log");
            var log = new StringBuilder();
            try
            {
                Directory.CreateDirectory(workDir);
                string folder = Path.Combine(workDir, MainWindow.FolderName);
                string vault = Path.Combine(workDir, MainWindow.VaultFileName);

                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                if (File.Exists(vault)) File.Delete(vault);

                // Test 1: Fast 250k PBKDF2-SHA512 Lock & Unlock speed
                Directory.CreateDirectory(folder);
                string recCodeFast;
                RecoveryMaterial recMatFast;
                CryptoVault.GenerateNewRecoveryKey(out recCodeFast, out recMatFast);
                byte[] passFast = CryptoVault.PasswordToUtf8("FastVault#2026");

                var swFastLock = Stopwatch.StartNew();
                CryptoVault.LockFolder(folder, vault, passFast, recMatFast, "FastHint");
                swFastLock.Stop();

                var swFastUnlock = Stopwatch.StartNew();
                RecoveryMaterial outFastRec;
                string outFastHint;
                CryptoVault.UnlockVaultWithPassword(vault, folder, passFast, out outFastRec, out outFastHint);
                swFastUnlock.Stop();
                File.Delete(vault);
                log.AppendLine("[PASS] Test 1: Fast 250k Lock=" + swFastLock.ElapsedMilliseconds + "ms, Unlock=" + swFastUnlock.ElapsedMilliseconds + "ms.");

                // Test 2: Populate rich .docx + tabbed .txt + subfolders & test Open Word guard
                string subA = Path.Combine(folder, "Tài khoản Ngân hàng");
                string subEmpty = Path.Combine(folder, "Thư mục trống");
                Directory.CreateDirectory(subA);
                Directory.CreateDirectory(subEmpty);

                string txtFile = Path.Combine(folder, "ghi_chu_tab.txt");
                string txtContent = "DichVu\t\tTaiKhoan\t\tMatKhau\r\nVCB\t\tdemo01\t\tSieuBaoMat@2026!\r\nTechcombank\tcorp_user\tTcb#999";
                File.WriteAllText(txtFile, txtContent, Encoding.UTF8);

                string docxFile = Path.Combine(subA, "Mật khẩu thẻ & Ví.docx");
                byte[] realDocxBytes = CreateRichTabAlignedDocxBytes();
                File.WriteAllBytes(docxFile, realDocxBytes);

                byte[] passLegacy = CryptoVault.PasswordToUtf8("Legacy600k#2026");
                string recCode600k;
                RecoveryMaterial recMat600k;
                CryptoVault.GenerateNewRecoveryKey(out recCode600k, out recMat600k, 600000);

                using (var openWord = new FileStream(docxFile, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                {
                    bool caught = false;
                    try { CryptoVault.LockFolder(folder, vault, passLegacy, recMat600k, "Hint600k"); }
                    catch (VaultLockedFilesException) { caught = true; }
                    if (!caught) throw new Exception("Test 2 FAILED: Open Word file not caught!");
                }
                log.AppendLine("[PASS] Test 2: Open Word file lock guard verified.");

                // Test 3: Legacy 600,000-iteration PSEC_V02 Vault Lock -> Unlock -> Re-Lock -> Recovery Key Rescue!
                CryptoVault.LockFolder(folder, vault, passLegacy, recMat600k, "Hint600k");
                VaultMetadata meta600 = CryptoVault.ReadMetadata(vault);
                if (meta600.Iterations != 600000)
                    throw new Exception("Test 3a FAILED: Expected 600000 iterations, got " + meta600.Iterations);

                RecoveryMaterial unlockedRec600;
                string unlockedHint600;
                CryptoVault.UnlockVaultWithPassword(vault, folder, CryptoVault.PasswordToUtf8("Legacy600k#2026"), out unlockedRec600, out unlockedHint600);
                // Re-lock with preserved RecoveryMaterial and verify existing 600k Recovery Code STILL works!
                CryptoVault.LockFolder(folder, vault, CryptoVault.PasswordToUtf8("NewPassAfterRelock#2026"), unlockedRec600, unlockedHint600);
                VaultMetadata metaAfterRelock = CryptoVault.ReadMetadata(vault);
                if (metaAfterRelock.Iterations != 600000)
                    throw new Exception("Test 3b FAILED: Legacy 600k iteration count not preserved on re-lock!");

                // Test 4: Lazy Zero-Disk RamVaultSession + DirectX WPF DocxFlowRenderer speed & tab alignment
                var swRamSession = Stopwatch.StartNew();
                using (RamVaultSession session = CryptoVault.OpenRamSession(vault, CryptoVault.PasswordToUtf8("NewPassAfterRelock#2026")))
                {
                    swRamSession.Stop();
                    if (Directory.Exists(folder) || session.Entries.Count != 2)
                        throw new Exception("Test 4a FAILED: Zero-Disk RAM session invalid!");

                    byte[] docxFromRam = session.ReadEntryBytes("Tài khoản Ngân hàng/Mật khẩu thẻ & Ví.docx");
                    var swRender = Stopwatch.StartNew();
                    FlowDocument fdoc = DocxFlowRenderer.RenderDocxBytes(docxFromRam, false, null);
                    swRender.Stop();

                    if (fdoc.Blocks.Count < 3)
                        throw new Exception("Test 4b FAILED: FlowDocument block count mismatch!");

                    // Verify both paragraph rows contain exact DOCX_TAB InlineUIContainer spacers!
                    int tabSpacerCount = 0;
                    foreach (Block b in fdoc.Blocks)
                    {
                        var p = b as Paragraph;
                        if (p == null) continue;
                        foreach (Inline inl in p.Inlines)
                        {
                            var iuc = inl as InlineUIContainer;
                            if (iuc != null)
                            {
                                var bd = iuc.Child as Border;
                                if (bd != null && string.Equals(bd.Tag as string, "DOCX_TAB", StringComparison.Ordinal) && bd.Width > 10)
                                    tabSpacerCount++;
                            }
                        }
                    }
                    if (tabSpacerCount != 4)
                        throw new Exception("Test 4c FAILED: Expected 4 exact DOCX_TAB column spacers, found " + tabSpacerCount);

                    string renderedDocxText = new TextRange(fdoc.ContentStart, fdoc.ContentEnd).Text;
                    if (!renderedDocxText.Contains("SDT_INS_OK") || renderedDocxText.Contains("DELETED_SECRET"))
                        throw new Exception("Test 4c2 FAILED: Word <w:sdt>/<w:ins>/<w:del> handling failed!");

                    string searchDocxText = CryptoVault.ExtractPlainTextForSearch(".docx", docxFromRam);
                    if (!searchDocxText.Contains("SDT_INS_OK") || searchDocxText.Contains("DELETED_SECRET"))
                        throw new Exception("Test 4c3 FAILED: Search extractor <w:del> exclusion failed!");

                    if (!CryptoVault.IsLikelyBinary(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x00, 0x01 }))
                        throw new Exception("Test 4c4 FAILED: Binary guard failed!");

                    FlowDocument txtDoc = DocxFlowRenderer.RenderPlainText(txtContent, true, 8, false, "SieuBaoMat");
                    var firstTxtPara = txtDoc.Blocks.FirstBlock as Paragraph;
                    if (firstTxtPara == null || firstTxtPara.Inlines.Count < 3)
                        throw new Exception("Test 4d FAILED: PlainText tab expansion or search highlight failed!");

                    string renderedTxt = new TextRange(txtDoc.ContentStart, txtDoc.ContentEnd).Text;
                    if (!renderedTxt.Contains("VCB             demo01          SieuBaoMat@2026!"))
                        throw new Exception("Test 4e FAILED: Deterministic tab-to-column expansion mismatch: " + renderedTxt);

                    log.AppendLine("[PASS] Test 4: Lazy RAM Session opened in " + swRamSession.ElapsedMilliseconds + "ms; .docx DirectWrite rendered in " + swRender.ElapsedMilliseconds + "ms (4 exact tab spacers & .txt columns verified).");
                }

                // Test 5: HMAC Tamper Detection + 600k Recovery Key Rescue after Re-Lock!
                string tampered = vault + ".bad";
                byte[] rawV = File.ReadAllBytes(vault);
                rawV[rawV.Length - 8] ^= 0x01;
                File.WriteAllBytes(tampered, rawV);
                bool caughtTamper = false;
                try
                {
                    RecoveryMaterial dummyR;
                    string dummyH;
                    CryptoVault.UnlockVaultWithPassword(tampered, folder, CryptoVault.PasswordToUtf8("NewPassAfterRelock#2026"), out dummyR, out dummyH);
                }
                catch (VaultCorruptException) { caughtTamper = true; }
                File.Delete(tampered);
                if (!caughtTamper) throw new Exception("Test 5a FAILED: Tamper not caught!");

                RecoveryMaterial rescuedRec;
                string rescuedHint;
                CryptoVault.UnlockVaultWithRecoveryKey(vault, folder, recCode600k.Replace("-", ""), out rescuedRec, out rescuedHint);
                if (!CryptoVault.FixedTimeEquals(File.ReadAllBytes(docxFile), realDocxBytes))
                    throw new Exception("Test 5b FAILED: Rescued .docx bytes mismatch!");
                CryptoVault.SecureDeleteDirectory(folder);
                log.AppendLine("[PASS] Test 3 & 5: HMAC tamper check + Legacy 600k Recovery Key rescue across re-lock verified 100%.");

                // Test 6: Live DirectX WPF MainWindow + RamViewerWindow startup & instant close (< 100ms, zero WebView2 lag!)
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var swGui = Stopwatch.StartNew();
                var mainWin = new MainWindow(workDir)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -32000,
                    Top = -32000,
                    ShowInTaskbar = false
                };
                mainWin.Show();
                PumpWpfDispatcher();
                swGui.Stop();

                using (RamVaultSession guiSession = CryptoVault.OpenRamSession(vault, CryptoVault.PasswordToUtf8("NewPassAfterRelock#2026")))
                {
                    var viewerWin = new RamViewerWindow(guiSession, false)
                    {
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -32000,
                        Top = -32000,
                        ShowInTaskbar = false
                    };
                    viewerWin.Show();
                    PumpWpfDispatcher();

                    // Pixel-level verification of .docx tab-stop vertical column alignment!
                    byte[] docxCheck = guiSession.ReadEntryBytes("Tài khoản Ngân hàng/Mật khẩu thẻ & Ví.docx");
                    FlowDocument liveDocx = DocxFlowRenderer.RenderDocxBytes(docxCheck, false, null);
                    var measureViewer = new FlowDocumentScrollViewer { Document = liveDocx, Width = 900, Height = 600 };
                    measureViewer.Measure(new Size(900, 600));
                    measureViewer.Arrange(new Rect(0, 0, 900, 600));
                    measureViewer.UpdateLayout();
                    PumpWpfDispatcher();

                    Rect rCol2Row1 = FindTokenStartRect(liveDocx, "demo01_vcb");
                    Rect rCol2Row2 = FindTokenStartRect(liveDocx, "admin_corp_vn");
                    Rect rCol3Row1 = FindTokenStartRect(liveDocx, "VcbSecret#2026");
                    Rect rCol3Row2 = FindTokenStartRect(liveDocx, "PassTCB_UltraSecret#999");

                    double driftCol2 = Math.Abs(rCol2Row1.Left - rCol2Row2.Left);
                    double driftCol3 = Math.Abs(rCol3Row1.Left - rCol3Row2.Left);
                    log.AppendLine(string.Format("[ALIGN] .docx Col2 X=({0:0.00} vs {1:0.00}, drift={2:0.00}px), Col3 X=({3:0.00} vs {4:0.00}, drift={5:0.00}px)",
                        rCol2Row1.Left, rCol2Row2.Left, driftCol2, rCol3Row1.Left, rCol3Row2.Left, driftCol3));

                    if (driftCol2 > 1.5 || driftCol3 > 1.5)
                        throw new Exception("Test 6b FAILED: .docx tab column pixel drift exceeded 1.5px!");

                    viewerWin.Close();
                    PumpWpfDispatcher();
                }

                var swClose = Stopwatch.StartNew();
                mainWin.Close();
                PumpWpfDispatcher();
                swClose.Stop();
                app.Shutdown();

                File.Delete(vault);
                log.AppendLine("[PASS] Test 6: Native WPF MainWindow booted in " + swGui.ElapsedMilliseconds + "ms, closed in " + swClose.ElapsedMilliseconds + "ms.");

                // Test 7: Multi-MB Streaming SeekableAesCbcReadStream + Smart Compression + Unaligned Random-Access Verification
                Directory.CreateDirectory(folder);
                string bigMediaPath = Path.Combine(folder, "01_large_video.mp4");
                byte[] bigMediaBytes = new byte[18 * 1024 * 1024 + 31337]; // Intentionally unaligned to 16-byte AES blocks & 64 KB chunks!
                using (var rng = new RNGCryptoServiceProvider())
                {
                    rng.GetBytes(bigMediaBytes);
                }
                File.WriteAllBytes(bigMediaPath, bigMediaBytes);

                string tailDocxPath = Path.Combine(folder, "zz_tail_passwords.docx");
                File.WriteAllBytes(tailDocxPath, realDocxBytes);

                byte[] expectedMediaSha;
                using (var sha = SHA256.Create()) { expectedMediaSha = sha.ComputeHash(bigMediaBytes); }
                Array.Clear(bigMediaBytes, 0, bigMediaBytes.Length);
                bigMediaBytes = null;

                int progressTicks = 0;
                var swBigLock = Stopwatch.StartNew();
                CryptoVault.LockFolder(folder, vault, CryptoVault.PasswordToUtf8("BigVault#2026"), recMatFast, "BigHint", delegate { progressTicks++; }, true);
                swBigLock.Stop();
                if (progressTicks == 0)
                    throw new Exception("Test 7a FAILED: Progress callback did not fire during multi-MB lock!");

                var swBigRam = Stopwatch.StartNew();
                using (RamVaultSession bigSession = CryptoVault.OpenRamSession(vault, CryptoVault.PasswordToUtf8("BigVault#2026"), delegate { progressTicks++; }))
                {
                    swBigRam.Stop();
                    // Seek directly past 18 MB ciphertext to read tail .docx using O(1) SeekableAesCbcReadStream!
                    byte[] tailDocxFromRam = bigSession.ReadEntryBytes("zz_tail_passwords.docx");
                    if (!CryptoVault.FixedTimeEquals(tailDocxFromRam, realDocxBytes))
                        throw new Exception("Test 7b FAILED: SeekableAesCbcReadStream tail entry mismatch!");
                }

                var swBigUnlock = Stopwatch.StartNew();
                RecoveryMaterial bigRecOut;
                string bigHintOut;
                CryptoVault.UnlockVaultWithPassword(vault, folder, CryptoVault.PasswordToUtf8("BigVault#2026"), out bigRecOut, out bigHintOut, delegate { progressTicks++; });
                swBigUnlock.Stop();

                byte[] actualMediaSha;
                using (var sha = SHA256.Create())
                using (var mfs = File.OpenRead(bigMediaPath))
                {
                    actualMediaSha = sha.ComputeHash(mfs);
                }
                if (!CryptoVault.FixedTimeEquals(expectedMediaSha, actualMediaSha))
                    throw new Exception("Test 7c FAILED: Multi-MB streaming unlock SHA-256 mismatch!");

                CryptoVault.SecureDeleteDirectory(folder);
                File.Delete(vault);
                log.AppendLine(string.Format("[PASS] Test 7: 18 MB unaligned streaming Lock={0}ms, SeekableRAM={1}ms, StreamingUnlock={2}ms (SHA-256 exact match, progressTicks={3}).",
                    swBigLock.ElapsedMilliseconds, swBigRam.ElapsedMilliseconds, swBigUnlock.ElapsedMilliseconds, progressTicks));

                log.AppendLine("ALL_V5_NATIVE_WPF_TESTS_PASSED");
                File.WriteAllText(logPath, log.ToString(), Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                log.AppendLine("SELF_TEST_ERROR: " + ex);
                try { File.WriteAllText(logPath, log.ToString(), Encoding.UTF8); } catch { }
                return 1;
            }
        }

        private static Rect FindTokenStartRect(FlowDocument doc, string token)
        {
            TextPointer cur = doc.ContentStart;
            while (cur != null && cur.CompareTo(doc.ContentEnd) < 0)
            {
                if (cur.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
                {
                    string run = cur.GetTextInRun(LogicalDirection.Forward);
                    int idx = run.IndexOf(token, StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        TextPointer hit = cur.GetPositionAtOffset(idx, LogicalDirection.Forward);
                        return hit.GetCharacterRect(LogicalDirection.Forward);
                    }
                }
                cur = cur.GetNextContextPosition(LogicalDirection.Forward);
            }
            throw new Exception("Token not found in FlowDocument: " + token);
        }
    }
}
