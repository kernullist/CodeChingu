using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.VisualStudio.PlatformUI;

namespace CodeChingu.Dialogs
{
    /// <summary>
    /// Modal dialog for reviewing code changes before applying them.
    /// </summary>
    public partial class CodeChangePreviewDialog : DialogWindow
    {
        public CodeChangePreviewDialog(string diffText, string description = null)
        {
            InitializeComponent();

            PopulateDiffDocument(diffText ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(description))
            {
                DescriptionTextBlock.Text = description;
            }
        }

        private void ApplyButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void PopulateDiffDocument(string diffText)
        {
            var document = new FlowDocument
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)),
                Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC9, 0xC9)),
                PagePadding = new Thickness(0)
            };

            foreach (var rawLine in diffText.Replace("\r\n", "\n").Split('\n'))
            {
                var paragraph = new Paragraph
                {
                    Margin = new Thickness(0),
                    Padding = new Thickness(4, 1, 4, 1)
                };

                var line = rawLine ?? string.Empty;
                if (line.StartsWith("+ ", StringComparison.Ordinal))
                {
                    paragraph.Background = new SolidColorBrush(Color.FromRgb(0x14, 0x3C, 0x28));
                    paragraph.Foreground = new SolidColorBrush(Color.FromRgb(0xB5, 0xEE, 0xC8));
                }
                else if (line.StartsWith("- ", StringComparison.Ordinal))
                {
                    paragraph.Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x1E, 0x1E));
                    paragraph.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0xB4));
                }
                else if (line.StartsWith("---", StringComparison.Ordinal) || line.StartsWith("+++", StringComparison.Ordinal))
                {
                    paragraph.Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x2D, 0x30));
                    paragraph.Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xDC, 0xFE));
                    paragraph.FontWeight = FontWeights.SemiBold;
                }
                else
                {
                    paragraph.Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xC9, 0xC9));
                }

                paragraph.Inlines.Add(new Run(line));
                document.Blocks.Add(paragraph);
            }

            DiffRichTextBox.Document = document;
        }
    }
}
