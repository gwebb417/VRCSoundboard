using System;
using System.Drawing;
using System.Windows.Forms;

namespace VRCSoundboard
{
    // Name for a new or renamed profile; for a new one also what it starts with and whether the current avatar uses it.
    class ProfileForm : Form
    {
        readonly TextBox name = new TextBox { Width = 330 }; readonly ComboBox copy = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        readonly CheckBox assign = new CheckBox { AutoSize = true, Margin = new Padding(3, 10, 3, 3) };
        public string ProfileName { get { return name.Text.Trim(); } }
        public int Copy { get { return copy.SelectedIndex; } }           // 0 everything, 1 without avatar triggers, 2 empty
        public bool Assign { get { return assign.Checked; } }

        // from == null: rename only. avatar == null: no avatar known.
        public ProfileForm(string suggested, string from, string avatar, Predicate<string> taken)
        {
            Text = from == null ? "Rename profile" : "New profile"; Font = new Font("Segoe UI", 9f); AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(370, from == null ? 110 : 215);
            var f = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12, 10, 12, 0) };
            f.Controls.Add(new Label { Text = "Name", AutoSize = true }); f.Controls.Add(name); name.Text = suggested; name.SelectAll();
            if (from != null)
            {
                copy.Items.AddRange(new object[] { "Copy the sounds and triggers from " + from, "Copy the sounds, but clear avatar triggers", "Empty" }); copy.SelectedIndex = 0;
                f.Controls.Add(new Label { Text = "Start with", AutoSize = true, Margin = new Padding(3, 10, 3, 0) }); f.Controls.Add(copy);
                if (avatar != null) { assign.Text = "Use it whenever I wear " + avatar.Replace("&", "&&"); assign.Checked = true; f.Controls.Add(assign); }
            }
            var ok = new Button { Text = "OK", AutoSize = true }; var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            ok.Click += delegate
            {
                if (ProfileName == "") { MessageBox.Show(this, "Enter a name.", Text); return; }
                if (taken(ProfileName)) { MessageBox.Show(this, "There is already a profile with that name.", Text); return; }
                DialogResult = DialogResult.OK;
            };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(7) };
            bar.Controls.Add(cancel); bar.Controls.Add(ok); AcceptButton = ok; CancelButton = cancel; Controls.Add(f); Controls.Add(bar);
        }
    }
}
