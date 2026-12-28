using System.Linq;
using System.Text;

namespace sk0ya.Loomo.App.Services;

/// <summary>テンプレートの置き場所・書き方・いまある一覧（§3）。MCP の <c>template_guide</c> がモデルへ返す——だから英語。
/// ファイルを書くのは Claude Code 自身の道具（Loomo の MCP はファイルを書かない）。</summary>
public static class TemplateGuide
{
    public static string Text(string? directory = null)
    {
        directory ??= LoomoFileTemplates.UserTemplatesDirectory;
        var list = new StringBuilder();
        foreach (var template in LoomoFileTemplates.LoadUser(directory))
        {
            list.Append("- ").Append(template.Title).Append(": ").Append(template.UserPath);
            if (template.LoadError is { } error)
                list.Append("\n    BROKEN: ").Append(error);
            if (template.Fields.Count > 0)
                list.Append("\n    fields: ").Append(string.Join(", ", template.Fields));
            if (!template.NeedsName && template.Files.Count > 0)
                list.Append("\n    files: ").Append(string.Join(", ", template.Files.Take(20).Select(file => file.TargetName)))
                    .Append(template.Files.Count > 20 ? ", …" : "");
            if (template.Description is { } description && description != template.UserPath)
                list.Append("\n    ").Append(description.ReplaceLineEndings(" "));
            list.Append('\n');
        }
        return $$$"""
            # The user's file templates in Loomo

            Templates live outside the repository, in:

              {{{directory}}}

            The user picks them in Loomo's 新規ファイル… window. You use and write the same ones with your own file tools.

            ## Folder template (one or more files created together)
              <templates>/<title>/template.json
              <templates>/<title>/...files, subfolders allowed...

            template.json:
              { "title": "月報セット", "description": "optional, one line", "fields": ["年月"] }

            - Every other file in the folder is created, with its relative path, in the folder the user chose.
            - {{年月}} in a file name or in the text is replaced with the value for that field.
            - "fields" lists what is asked, in order. Only the listed names are replaced; any other {{...}} stays as it is.
              If "fields" is omitted, every {{...}} found becomes a field (except ${{...}}).
            - Filled in automatically (list them in "fields" too, if you write it): {{date}} (2026-01-31), {{year}}, {{namespace}}, {{project}}.
            - Field names may not contain braces or characters that are invalid in file names. Write names in the user's language.
            - A folder without template.json is only a heading in the list.

            ## Single-file template
              <templates>/Controller.cs   "Orders" creates Orders.cs; {{name}} {{namespace}} {{project}} {{date}} {{year}} are replaced.

            ## Using a template
            1. Find it in the list below and read its files. Ask for a field value only if you cannot tell it from the request.
            2. Write each file into the target folder with the fields replaced. Never overwrite an existing file: stop and ask.
            3. Copy files without fields, and binary files, byte for byte, and keep the text encoding (some are Shift_JIS).
            4. Then fill in the content the user asked for. What you create is not in Loomo's undo history; list the files you made.

            ## Making a template from existing files
            Only when the user asks. Copy the files (never move them), replace what changes each time with a field in both names
            and text, and write template.json. If the title already exists, ask before changing it. No secrets or personal data.

            ## Templates now
            {{{(list.Length == 0 ? "(none)" : list.ToString().TrimEnd())}}}
            """;
    }
}
