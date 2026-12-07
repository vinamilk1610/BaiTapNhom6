using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace EditorC
{
    public partial class Form1 : Form
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref Point lParam);

        private const int WM_SETREDRAW = 0x000B;
        private const int EM_GETEVENTMASK = 0x043B;
        private const int EM_SETEVENTMASK = 0x0445;
        private const int EM_GETSCROLLPOS = 0x04DD;
        private const int EM_SETSCROLLPOS = 0x04DE;

        // ====== Trạng thái ======
        private string currentFile = null;
        private bool dirty = false;
        private bool highlighting = false;

        // ====== Tô màu ======
        private static readonly Regex KeywordRegex = new Regex(
            @"\b(int|float|double|char|long|short|signed|unsigned|void|bool|if|else|for|while|do|switch|case|default|break|continue|return|goto|struct|union|enum|typedef|const|static|extern|sizeof|include|define|main|using|namespace|class|true|false)\b",
            RegexOptions.Compiled);

        // Chuỗi trong ngoặc kép / nháy đơn và chú thích (token nào gặp trước thì thắng)
        private static readonly Regex TokenRegex = new Regex(
            @"(?<comment>//[^\n]*|/\*[\s\S]*?(\*/|$))|(?<string>""(?:[^""\\\n]|\\.)*""?|'(?:[^'\\\n]|\\.)*'?)",
            RegexOptions.Compiled);
        // ====== Sự kiện ======
        private Stack<string> undoStack = new Stack<string>();
        private Stack<string> redoStack = new Stack<string>();

        private string lastText = "";
        private bool restoring = false;
        //shift-tab
        private void rtbCode_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                InsertNewLineWithIndent();
                return;
            }

            if (e.Control && e.KeyCode == Keys.Z)
            {
                e.SuppressKeyPress = true;
                UndoCode();
                return;
            }

            if (e.Control && e.KeyCode == Keys.Y)
            {
                e.SuppressKeyPress = true;
                RedoCode();
                return;
            }
        }
        private void InsertNewLineWithIndent()
        {
            int pos = rtbCode.SelectionStart;
            string text = rtbCode.Text;

            int lineStart = pos == 0
                ? 0
                : text.LastIndexOf('\n', pos - 1) + 1;

            string before = text.Substring(
                lineStart, pos - lineStart);

            int indent = before.Length -
                         before.TrimStart(' ').Length;

            bool open = before.TrimEnd().EndsWith("{");

            bool between = open &&
                           pos < text.Length &&
                           text[pos] == '}';

            string innerIndent =
                new string(' ', indent + (open ? 4 : 0));

            if (between)
            {
                rtbCode.SelectedText =
                    Environment.NewLine +
                    innerIndent +
                    Environment.NewLine +
                    new string(' ', indent);

                rtbCode.SelectionStart =
                    pos + Environment.NewLine.Length +
                    innerIndent.Length;
            }
            else
            {
                rtbCode.SelectedText =
                    Environment.NewLine + innerIndent;
            }
        }
        private const string Template =
@"#include <stdio.h>

int main()
{
    printf(""Hello, World!\n"");
    return 0;
}
";

        public Form1()
        {
            InitializeComponent();
            rtbCode.KeyDown += rtbCode_KeyDown;
            rtbCode.KeyPress += rtbCode_KeyPress;
            typeof(Panel).GetProperty("DoubleBuffered",
                BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(pnlLineNumbers, true, null);

            restoring = true;
            rtbCode.Text = Template;
            restoring = false;

            lastText = rtbCode.Text;
            undoStack.Clear();
            redoStack.Clear();

            dirty = false;
            UpdateTitle();
            SetStatus("Ready", Color.Green);

            Highlight();
        }
            
        

        private void tạoMớiToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!ConfirmSave()) return;
            currentFile = null;
            rtbCode.Clear();
            SetStatus("Ready", Color.Green);
            dirty = false;
            UpdateTitle();
        }

        private void mởFileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!ConfirmSave()) return;
            using (var dlg = new OpenFileDialog { Filter = "C++ files (*.cpp)|*.cpp|All files (*.*)|*.*" })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                currentFile = dlg.FileName;
                rtbCode.Text = File.ReadAllText(currentFile);
                dirty = false;
                UpdateTitle();
                SetStatus("Ready", Color.Green);
            }
        }

        private void pnlLineNumbers_Paint(object sender, PaintEventArgs e)
        {
            string[] lines = rtbCode.Text.Split('\n');   // mỗi phần tử = 1 dòng
            int charIndex = 0;                           // vị trí ký tự đầu của dòng đang xét
            int fontHeight = rtbCode.Font.Height;

            using (var brush = new SolidBrush(Color.Gray))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Far })
            {
                for (int i = 0; i < lines.Length; i++)
                {
                    // Toạ độ Y của dòng này trong RichTextBox (đã tính cả thanh cuộn)
                    Point pt = rtbCode.GetPositionFromCharIndex(charIndex);
                    charIndex += lines[i].Length + 1;    // +1 cho ký tự '\n'

                    if (pt.Y > pnlLineNumbers.Height) break;   // dòng nằm dưới vùng nhìn thấy
                    if (pt.Y + fontHeight < 0) continue;       // dòng nằm trên vùng nhìn thấy

                    var rect = new RectangleF(0, pt.Y, pnlLineNumbers.Width - 8, fontHeight + 2);
                    e.Graphics.DrawString((i + 1).ToString(), rtbCode.Font, brush, rect, fmt);
                }
            }
        }

        private void pnlLineNumbers_Resize(object sender, EventArgs e)
        {
            pnlLineNumbers.Invalidate();
        }

        private void rtbCode_VScroll(object sender, EventArgs e)
        {
            pnlLineNumbers.Invalidate();
        
        }

        private void rtbCode_TextChanged(object sender, EventArgs e)
        {
            if (highlighting) return;

            if (!restoring && lastText != rtbCode.Text)
            {
                undoStack.Push(lastText);
                redoStack.Clear();

                lastText = rtbCode.Text;
            }

            if (!dirty)
            {
                dirty = true;
                UpdateTitle();
            }

            if (!restoring)
                Highlight();

            pnlLineNumbers.Invalidate();
        }

        private void Highlight()
        {
            if (highlighting) return;
            highlighting = true;

            IntPtr h = rtbCode.Handle;
            int selStart = rtbCode.SelectionStart;
            int selLen = rtbCode.SelectionLength;

            Point scroll = Point.Empty;
            SendMessage(h, EM_GETSCROLLPOS, IntPtr.Zero, ref scroll);
            IntPtr mask = SendMessage(h, EM_GETEVENTMASK, IntPtr.Zero, IntPtr.Zero);
            SendMessage(h, EM_SETEVENTMASK, IntPtr.Zero, IntPtr.Zero);   // tắt sự kiện
            SendMessage(h, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);      // tắt vẽ lại

            try
            {
                string text = rtbCode.Text;

                // 1. Tất cả về màu đen
                rtbCode.SelectAll();
                rtbCode.SelectionColor = Color.Black;

                // 2. Từ khóa -> Blue
                foreach (Match m in KeywordRegex.Matches(text))
                    ColorRange(m.Index, m.Length, Color.Blue);

                // 3. Chuỗi -> Brown, chú thích -> Green (đè lên từ khóa nằm trong đó)
                foreach (Match m in TokenRegex.Matches(text))
                    ColorRange(m.Index, m.Length, m.Groups["comment"].Success ? Color.Green : Color.Brown);
            }
            finally
            {
                rtbCode.Select(selStart, selLen);
                SendMessage(h, EM_SETSCROLLPOS, IntPtr.Zero, ref scroll);
                SendMessage(h, EM_SETEVENTMASK, IntPtr.Zero, mask);
                SendMessage(h, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                rtbCode.Invalidate();
                highlighting = false;
            }
        }

        private void ColorRange(int start, int length, Color c)
        {
            rtbCode.Select(start, length);
            rtbCode.SelectionColor = c;
        }

        // Tự đóng ngoặc / nháy, Tab = 4 khoảng trắng, Enter tự thụt lề
        private void rtbCode_KeyPress(object sender, KeyPressEventArgs e)
        {
            int pos = rtbCode.SelectionStart;
            int length = rtbCode.SelectionLength;
            string selectedText = rtbCode.SelectedText;

            if (e.KeyChar == '(')
            {
                rtbCode.SelectedText = "(" + selectedText + ")";
                rtbCode.SelectionStart = pos + 1;
                rtbCode.SelectionLength = length;
                e.Handled = true;
            }
            else if (e.KeyChar == '"')
            {
                rtbCode.SelectedText = "\"" + selectedText + "\"";
                rtbCode.SelectionStart = pos + 1;
                rtbCode.SelectionLength = length;
                e.Handled = true;
            }
        }

        private void mnuSave_Click(object sender, EventArgs e)
        {
            SaveFile();
        }

        private void mnuExit_Click(object sender, EventArgs e)
        {
            Close();
        }
        private void Form1_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (!ConfirmSave()) e.Cancel = true;
        }

        private void UpdateTitle()
        {
            string name = currentFile == null ? "Untitled.cpp" : Path.GetFileName(currentFile);
            Text = name + (dirty ? " *" : "") + " - Bài tập LT Windows";
        }

        private bool ConfirmSave()
        {
            if (!dirty) return true;
            var r = MessageBox.Show("File chưa lưu. Bạn có muốn lưu không?", "Bài tập LT Windows",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return SaveFile();
            return true;
        }

        private void SaveToFile(string path)
        {
            string text = rtbCode.Text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
            File.WriteAllText(path, text);
            dirty = false;
            UpdateTitle();
        }

        private bool SaveFile()
        {
            if (currentFile == null)
            {
                using (var dlg = new SaveFileDialog
                {
                    Filter = "C++ files (*.cpp)|*.cpp",
                    DefaultExt = "cpp",
                    AddExtension = true
                })
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return false;
                    currentFile = dlg.FileName;
                }
            }
            SaveToFile(currentFile);
            return true;
        }

        private void mnuCompile_Click(object sender, EventArgs e)
        {
            Compile(false);
        }

        private void mnuRun_Click(object sender, EventArgs e)
        {
            Compile(true);
        }
        private string ExePath
        {
            get { return Path.ChangeExtension(currentFile, ".exe"); }
        }

        private void Compile(bool run)
        {
            // Nếu file chưa được lưu -> mở hộp thoại để lưu file
            if (currentFile == null)
            {
                if (!SaveFile()) { SetStatus("Đã hủy biên dịch.", Color.Red); return; }
            }
            else if (dirty)
            {
                SaveToFile(currentFile);
            }

            var psi = new ProcessStartInfo("gcc.exe",
                "\"" + currentFile + "\" -o \"" + ExePath + "\" -Wall -lstdc++")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(currentFile)
            };

            try
            {
                using (var p = Process.Start(psi))
                {
                    string err = p.StandardError.ReadToEnd();
                    p.WaitForExit();

                    if (p.ExitCode != 0)
                    {
                        SetStatus(err.Trim(), Color.Red);   // kết quả lỗi biên dịch, chữ đỏ
                        return;
                    }
                }
            }
            catch (Win32Exception)
            {
                SetStatus("Không tìm thấy gcc.exe. Hãy cài MinGW-w64 và thêm vào PATH.", Color.Red);
                return;
            }

            if (run) RunProgram();
            else SetStatus("Compilation succeeded.", Color.Green);
        }

        // Chạy file .exe vừa biên dịch, lấy kết quả in ra và hiện ở StatusStrip (chữ xanh)
        private void RunProgram()
        {
            // Code có dùng scanf / cin... -> hỏi người dùng nhập dữ liệu trước khi chạy
            string input = "";
            if (Regex.IsMatch(rtbCode.Text, @"\b(scanf|scanf_s|cin|gets|fgets|getchar|getline)\b"))
            {
                input = AskInput();
                if (input == null) { SetStatus("Đã hủy thực thi.", Color.Red); return; }
            }

            var psi = new ProcessStartInfo(ExePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(ExePath)
            };

            try
            {
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    var errTask = p.StandardError.ReadToEndAsync();

                    // Đưa dữ liệu đã nhập cho chương trình (scanf sẽ đọc từ đây), rồi đóng input
                    try
                    {
                        p.StandardInput.Write(input);
                        p.StandardInput.Close();
                    }
                    catch (IOException) { }   // chương trình đã kết thúc trước khi đọc hết input

                    if (!p.WaitForExit(5000))
                    {
                        try { p.Kill(); } catch { }
                        SetStatus("Chương trình chạy quá 5 giây nên đã bị dừng.", Color.Red);
                        return;
                    }

                    string output = outTask.Result.Trim();
                    string error = errTask.Result.Trim();

                    if (p.ExitCode != 0)
                    {
                        string result = string.IsNullOrEmpty(error)
                            ? "Execution failed. Exit code: " + p.ExitCode
                            : error;

                        SetStatus(result, Color.Red);
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(output))
                            output = "(Chương trình không in ra gì)";

                        SetStatus(output, Color.Green);
                    }
                }
            }
            catch (Exception ex)
            {
                SetStatus("Không chạy được chương trình: " + ex.Message, Color.Red);
            }
        }

        // Hộp thoại nhỏ để nhập dữ liệu cho scanf / cin (trả về null nếu bấm Hủy)
        private string AskInput()
        {
            using (var dlg = new Form())
            {
                dlg.Text = "Nhập dữ liệu cho chương trình";
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ClientSize = new Size(420, 250);

                var lbl = new Label
                {
                    Text = "Nhập các giá trị (cách nhau bằng dấu cách hoặc xuống dòng):",
                    Left = 10,
                    Top = 10,
                    AutoSize = true
                };
                var txt = new TextBox
                {
                    Left = 10,
                    Top = 35,
                    Width = 400,
                    Height = 160,
                    Multiline = true,
                    AcceptsReturn = true,
                    ScrollBars = ScrollBars.Vertical,
                    Font = new Font("Cascadia Mono", 11)
                };
                var ok = new Button { Text = "Chạy", DialogResult = DialogResult.OK, Left = 240, Top = 210, Width = 80 };
                var cancel = new Button { Text = "Hủy", DialogResult = DialogResult.Cancel, Left = 330, Top = 210, Width = 80 };

                dlg.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
                dlg.CancelButton = cancel;
                dlg.Shown += (s, e) => txt.Focus();

                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                return txt.Text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine) + Environment.NewLine;
            }
        }

        private void lblStatus_ItemClicked(object sender, ToolStripItemClickedEventArgs e)
        {

        }
        private const int MaxStatusLines = 10;   // số dòng tối đa hiện trên StatusStrip

        private void SetStatus(string text, Color color)
        {
            string[] lines = text.Replace("\r", "").Split('\n');
            int n = Math.Min(lines.Length, MaxStatusLines);

            lblStatus.Text = string.Join(Environment.NewLine, lines, 0, n);
            
            lblStatus.ForeColor = color;
        }

        private void lblStatus_Click(object sender, EventArgs e)
        {

        }

        private void mnuBuild_Click(object sender, EventArgs e)
        {

        }

        private void btnNew_Click(object sender, EventArgs e)
        {
            if (!ConfirmSave()) return;
            currentFile = null;
            rtbCode.Clear();
            SetStatus("Ready", Color.Green);
            dirty = false;
            UpdateTitle();
        }

        private void btnOpen_Click(object sender, EventArgs e)
        {
            if (!ConfirmSave()) return;
            using (var dlg = new OpenFileDialog { Filter = "C++ files (*.cpp)|*.cpp|All files (*.*)|*.*" })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                currentFile = dlg.FileName;
                rtbCode.Text = File.ReadAllText(currentFile);
                dirty = false;
                UpdateTitle();
                SetStatus("Ready", Color.Green);
            }
        }

        private void btnRun_Click(object sender, EventArgs e)
        {
            Compile(true);
        }
        private void IndentCode()
        {
            int start = rtbCode.SelectionStart;
            int length = rtbCode.SelectionLength;

            // Không chọn đoạn code: chèn 4 dấu cách tại con trỏ
            if (length == 0)
            {
                rtbCode.SelectedText = "    ";
                return;
            }

            int firstLine = rtbCode.GetLineFromCharIndex(start);
            int lastLine = rtbCode.GetLineFromCharIndex(start + length - 1);

            int count = lastLine - firstLine + 1;

            // Thụt lề từ dưới lên trên để không sai vị trí
            for (int i = lastLine; i >= firstLine; i--)
            {
                int lineStart = rtbCode.GetFirstCharIndexFromLine(i);

                rtbCode.Select(lineStart, 0);
                rtbCode.SelectedText = "    ";
            }

            // Giữ lại vùng code đã chọn
            rtbCode.Select(start + 4, length + count * 4);
        }
        private void OutdentCode()
        {
            int start = rtbCode.SelectionStart;
            int length = rtbCode.SelectionLength;

            int firstLine = rtbCode.GetLineFromCharIndex(start);

            int lastLine = length == 0
                ? firstLine
                : rtbCode.GetLineFromCharIndex(start + length - 1);

            int totalRemoved = 0;
            int firstRemoved = 0;

            for (int i = lastLine; i >= firstLine; i--)
            {
                int lineStart = rtbCode.GetFirstCharIndexFromLine(i);

                if (lineStart < 0) continue;

                int remove = 0;

                while (remove < 4 &&
                       lineStart + remove < rtbCode.TextLength &&
                       rtbCode.Text[lineStart + remove] == ' ')
                {
                    remove++;
                }

                if (remove == 0 &&
                    lineStart < rtbCode.TextLength &&
                    rtbCode.Text[lineStart] == '\t')
                {
                    remove = 1;
                }

                if (i == firstLine)
                    firstRemoved = remove;

                if (remove > 0)
                {
                    rtbCode.Select(lineStart, remove);
                    rtbCode.SelectedText = "";
                    totalRemoved += remove;
                }
            }

            if (length == 0)
            {
                int lineStart = rtbCode.GetFirstCharIndexFromLine(firstLine);
                int newPosition = Math.Max(lineStart, start - firstRemoved);

                rtbCode.SelectionStart = newPosition;
            }
            else
            {
                int newStart = Math.Max(0, start - firstRemoved);
                int newLength = Math.Max(0, length - totalRemoved + firstRemoved);

                rtbCode.Select(newStart, newLength);
            }
        }
        private void UndoCode()
        {
            if (undoStack.Count == 0) return;

            redoStack.Push(rtbCode.Text);

            restoring = true;
            rtbCode.Text = undoStack.Pop();
            lastText = rtbCode.Text;
            rtbCode.SelectionStart = rtbCode.TextLength;
            restoring = false;

            Highlight();
            pnlLineNumbers.Invalidate();
        }

        private void RedoCode()
        {
            if (redoStack.Count == 0) return;

            undoStack.Push(rtbCode.Text);

            restoring = true;
            rtbCode.Text = redoStack.Pop();
            lastText = rtbCode.Text;
            rtbCode.SelectionStart = rtbCode.TextLength;
            restoring = false;

            Highlight();
            pnlLineNumbers.Invalidate();
        }
    }
}

