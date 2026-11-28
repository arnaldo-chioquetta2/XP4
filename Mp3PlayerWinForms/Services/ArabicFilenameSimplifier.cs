using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace XP3.Services
{
    public sealed class ArabicRenamePreviewItem
    {
        public string OriginalPath { get; set; }
        public string SuggestedPath { get; set; }
        public string Status { get; set; }
        public bool HasArabic { get; set; }
        public bool CanRename { get; set; }
        public bool DuplicateAdjusted { get; set; }
        public string OriginalArtist { get; set; }
        public string SuggestedArtist { get; set; }
        public string OriginalTitle { get; set; }
        public string SuggestedTitle { get; set; }
        public bool HasMetadataChanges =>
            !string.IsNullOrWhiteSpace(SuggestedArtist) && !string.Equals(OriginalArtist, SuggestedArtist, StringComparison.Ordinal)
            || !string.IsNullOrWhiteSpace(SuggestedTitle) && !string.Equals(OriginalTitle, SuggestedTitle, StringComparison.Ordinal);

        public string OriginalName => Path.GetFileName(OriginalPath);
        public string SuggestedName => string.IsNullOrEmpty(SuggestedPath) ? string.Empty : Path.GetFileName(SuggestedPath);
    }

    public sealed class ArabicRenameExecutionSummary
    {
        public int Renamed { get; set; }
        public int Kept { get; set; }
        public int Ignored { get; set; }
        public int Failures { get; set; }
        public List<string> FailureDetails { get; } = new List<string>();
    }

    public static class ArabicFilenameSimplifier
    {
        private static readonly StringComparer ComparadorWindows = StringComparer.OrdinalIgnoreCase;

        public static bool ContainsArabic(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;

            foreach (char character in value)
            {
                if (IsArabicCharacter(character))
                    return true;
            }

            return false;
        }

        public static string SimplifyFileName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                return null;

            string extension = Path.GetExtension(fileName);
            string baseName = Path.GetFileNameWithoutExtension(fileName);
            string simplifiedBase = SimplifyBaseName(baseName);
            return string.IsNullOrWhiteSpace(simplifiedBase) ? null : simplifiedBase + extension;
        }

        public static string SimplifyText(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || !ContainsArabic(value)) return value;
            string simplified = SimplifyBaseName(value);
            return string.IsNullOrWhiteSpace(simplified) ? null : simplified;
        }

        public static List<ArabicRenamePreviewItem> CreatePreview(
            string folderPath,
            Func<string, bool> arquivoJaCadastrado)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                throw new DirectoryNotFoundException(folderPath);

            var files = Directory.GetFiles(folderPath, "*.mp3", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var occupiedByDirectory = BuildOccupiedNames(files);
            var reservedByDirectory = new Dictionary<string, HashSet<string>>(ComparadorWindows);
            var result = new List<ArabicRenamePreviewItem>();

            foreach (string path in files)
            {
                string fileName = Path.GetFileName(path);
                bool arabicInFileName = ContainsArabic(Path.GetFileNameWithoutExtension(fileName));
                string artist = null;
                string title = null;
                try
                {
                    using (var taggedFile = TagLib.File.Create(path))
                    {
                        artist = taggedFile.Tag.FirstPerformer;
                        title = taggedFile.Tag.Title;
                    }
                }
                catch { }
                if (string.IsNullOrWhiteSpace(artist))
                {
                    string parentName = Path.GetFileName(Path.GetDirectoryName(path));
                    if (ContainsArabic(parentName)) artist = parentName;
                }
                if (string.IsNullOrWhiteSpace(title))
                {
                    string fileTitle = Path.GetFileNameWithoutExtension(fileName);
                    if (ContainsArabic(fileTitle)) title = fileTitle;
                }
                bool arabicInArtist = ContainsArabic(artist);
                bool arabicInTitle = ContainsArabic(title);
                if (!arabicInFileName && !arabicInArtist && !arabicInTitle) continue;

                var item = new ArabicRenamePreviewItem
                {
                    OriginalPath = path,
                    HasArabic = true,
                    OriginalArtist = artist,
                    SuggestedArtist = arabicInArtist ? SimplifyText(artist) : artist,
                    OriginalTitle = title,
                    SuggestedTitle = arabicInTitle ? SimplifyText(title) : title
                };

                bool cadastrado;
                try
                {
                    cadastrado = arquivoJaCadastrado != null && arquivoJaCadastrado(path);
                }
                catch (Exception ex)
                {
                    item.Status = "Não foi possível verificar o cadastro — mantido";
                    item.CanRename = false;
                    EmitLog($"Evento=Previa Original={path} Status=FALHA_VERIFICACAO Motivo={ex.Message}");
                    result.Add(item);
                    continue;
                }

                if (cadastrado)
                {
                    item.Status = "Já cadastrado — renomeação não realizada";
                    item.CanRename = false;
                    EmitLog($"Evento=Previa Original={path} Status=JA_CADASTRADO");
                    result.Add(item);
                    continue;
                }

                if (!arabicInFileName)
                {
                    bool revisao = (arabicInArtist && item.SuggestedArtist == null)
                        || (arabicInTitle && item.SuggestedTitle == null);
                    item.Status = revisao
                        ? "REVISÃO MANUAL NECESSÁRIA nos metadados; tags originais preservadas"
                        : "Sugestão de artista/título; nome físico preservado";
                    item.CanRename = false;
                    EmitLog($"Evento=Previa Original={path} ArabeArtista={arabicInArtist} ArabeTitulo={arabicInTitle} Status={(revisao ? "REVISAO_MANUAL" : "METADADOS")}");
                    result.Add(item);
                    continue;
                }

                string suggestedName = SimplifyFileName(fileName);
                if (string.IsNullOrWhiteSpace(suggestedName))
                {
                    item.Status = "REVISÃO MANUAL NECESSÁRIA";
                    item.CanRename = false;
                    EmitLog($"Evento=Previa Original={path} Status=REVISAO_MANUAL");
                    result.Add(item);
                    continue;
                }

                if (!IsValidFileName(suggestedName))
                {
                    item.Status = "REVISÃO MANUAL NECESSÁRIA — nome inválido";
                    item.CanRename = false;
                    EmitLog($"Evento=Previa Original={path} Sugestao={suggestedName} Status=REVISAO_MANUAL_NOME_INVALIDO");
                    result.Add(item);
                    continue;
                }

                string directory = Path.GetDirectoryName(path);
                HashSet<string> occupied = occupiedByDirectory[directory];
                HashSet<string> reserved = GetOrCreate(reservedByDirectory, directory);
                string finalName = FindAvailableName(suggestedName, occupied, reserved);
                item.SuggestedPath = Path.Combine(directory, finalName);
                item.DuplicateAdjusted = !string.Equals(finalName, suggestedName, StringComparison.Ordinal);
                item.Status = item.DuplicateAdjusted
                    ? "Nome ajustado para evitar duplicidade"
                    : "Pronto para renomear";
                item.CanRename = !string.Equals(path, item.SuggestedPath, StringComparison.OrdinalIgnoreCase);
                reserved.Add(finalName);
                EmitLog($"Evento=Previa Original={path} Sugestao={finalName} Status={(item.DuplicateAdjusted ? "DUPLICIDADE_AJUSTADA" : "VALIDO")}");
                result.Add(item);
            }

            return result;
        }

        public static ArabicRenameExecutionSummary Execute(
            IList<ArabicRenamePreviewItem> preview,
            Func<string, bool> arquivoJaCadastrado)
        {
            var summary = new ArabicRenameExecutionSummary();
            if (preview == null)
                return summary;

            var directories = preview.Where(item => item != null)
                .Select(item => Path.GetDirectoryName(item.OriginalPath))
                .Where(directory => !string.IsNullOrEmpty(directory))
                .Distinct(ComparadorWindows)
                .ToList();
            var currentFiles = directories.SelectMany(directory => Directory.GetFiles(directory));
            var occupiedByDirectory = BuildOccupiedNames(currentFiles);
            var reservedByDirectory = new Dictionary<string, HashSet<string>>(ComparadorWindows);

            foreach (ArabicRenamePreviewItem item in preview)
            {
                if (item == null || !item.CanRename)
                {
                    summary.Kept++;
                    continue;
                }

                try
                {
                    if (!File.Exists(item.OriginalPath))
                    {
                        summary.Failures++;
                        summary.FailureDetails.Add($"{item.OriginalName}: arquivo original não existe");
                        EmitLog($"Evento=Renomeacao Original={item.OriginalPath} Resultado=FALHA Motivo=ArquivoInexistente");
                        continue;
                    }

                    if (arquivoJaCadastrado != null && arquivoJaCadastrado(item.OriginalPath))
                    {
                        summary.Ignored++;
                        item.Status = "Já cadastrado — renomeação não realizada";
                        EmitLog($"Evento=Renomeacao Original={item.OriginalPath} Resultado=IGNORADO Motivo=JaCadastrado");
                        continue;
                    }

                    string directory = Path.GetDirectoryName(item.OriginalPath);
                    HashSet<string> occupied = GetOrCreate(occupiedByDirectory, directory);
                    HashSet<string> reserved = GetOrCreate(reservedByDirectory, directory);
                    string requestedName = Path.GetFileName(item.SuggestedPath);
                    string finalName = FindAvailableName(requestedName, occupied, reserved);
                    string destination = Path.Combine(directory, finalName);

                    if (string.Equals(item.OriginalPath, destination, StringComparison.OrdinalIgnoreCase))
                    {
                        summary.Kept++;
                        continue;
                    }

                    File.Move(item.OriginalPath, destination);
                    occupied.Remove(Path.GetFileName(item.OriginalPath));
                    occupied.Add(finalName);
                    reserved.Add(finalName);
                    item.SuggestedPath = destination;
                    item.Status = string.Equals(finalName, requestedName, StringComparison.Ordinal)
                        ? "Renomeado"
                        : "Renomeado com ajuste de duplicidade";
                    summary.Renamed++;
                    EmitLog($"Evento=Renomeacao Original={item.OriginalPath} Destino={destination} Resultado=SUCESSO");
                }
                catch (Exception ex)
                {
                    summary.Failures++;
                    summary.FailureDetails.Add($"{item.OriginalName}: {ex.Message}");
                    EmitLog($"Evento=Renomeacao Original={item.OriginalPath} Destino={item.SuggestedPath} Resultado=FALHA Motivo={ex.Message}");
                }
            }

            return summary;
        }

        public static string GetFirstAvailableFileName(string directory, string requestedName)
        {
            if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(requestedName))
                throw new ArgumentException("Diretório e nome são obrigatórios.");

            var occupied = new HashSet<string>(
                Directory.GetFiles(directory).Select(Path.GetFileName),
                ComparadorWindows);
            return FindAvailableName(requestedName, occupied, new HashSet<string>(ComparadorWindows));
        }

        private static string SimplifyBaseName(string value)
        {
            var withoutArabic = new StringBuilder(value.Length);
            foreach (char character in value)
            {
                if (!IsArabicCharacter(character))
                    withoutArabic.Append(character);
            }

            string result = Regex.Replace(withoutArabic.ToString(), @"\s+", " ").Trim();
            result = Regex.Replace(result, @"\(\s*\)", string.Empty);
            result = Regex.Replace(result, @"\s+([,;.!?\)])", "$1");
            result = Regex.Replace(result, @"([\(\[])\s+", "$1");
            result = Regex.Replace(result, @"\s{2,}", " ").Trim();

            string[] separatorParts = result.Split(new[] { " - " }, 2, StringSplitOptions.None);
            if (separatorParts.Length == 2)
            {
                string right = separatorParts[1].Trim();
                if (right.StartsWith("(", StringComparison.Ordinal)
                    && right.EndsWith(")", StringComparison.Ordinal)
                    && right.IndexOf('(', 1) < 0
                    && right.IndexOf(')', 0, right.Length - 1) < 0)
                {
                    separatorParts[1] = right.Substring(1, right.Length - 2).Trim();
                    result = string.Join(" - ", separatorParts);
                }
            }

            result = Regex.Replace(result, @"([,;.!?])\1+", "$1");
            result = Regex.Replace(result, @"^\s*-+\s*", string.Empty);
            result = Regex.Replace(result, @"\s*-+\s*$", string.Empty);
            result = Regex.Replace(result, @"\s*-\s*-+\s*", " - ");
            result = Regex.Replace(result, @"\s{2,}", " ").Trim(' ', '-', '_');
            return result;
        }

        private static bool IsArabicCharacter(char character)
        {
            int code = character;
            return (code >= 0x0600 && code <= 0x06FF)
                || (code >= 0x0870 && code <= 0x089F)
                || (code >= 0x0750 && code <= 0x077F)
                || (code >= 0x08A0 && code <= 0x08FF)
                || (code >= 0x10EC0 && code <= 0x10EFF)
                || (code >= 0x1EE00 && code <= 0x1EEFF)
                || (code >= 0xFB50 && code <= 0xFDFF)
                || (code >= 0xFE70 && code <= 0xFEFF);
        }

        private static bool IsValidFileName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return false;

            string baseName = Path.GetFileNameWithoutExtension(fileName).TrimEnd(' ', '.');
            if (baseName.Length == 0)
                return false;

            string upper = baseName.ToUpperInvariant();
            string[] reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
            return !reserved.Contains(upper, StringComparer.Ordinal);
        }

        private static Dictionary<string, HashSet<string>> BuildOccupiedNames(IEnumerable<string> paths)
        {
            var result = new Dictionary<string, HashSet<string>>(ComparadorWindows);
            foreach (string path in paths ?? Enumerable.Empty<string>())
            {
                string directory = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(directory))
                    continue;
                GetOrCreate(result, directory).Add(Path.GetFileName(path));
            }
            return result;
        }

        private static HashSet<string> GetOrCreate(Dictionary<string, HashSet<string>> values, string key)
        {
            if (!values.TryGetValue(key, out HashSet<string> value))
            {
                value = new HashSet<string>(ComparadorWindows);
                values[key] = value;
            }
            return value;
        }

        private static string FindAvailableName(string requestedName, HashSet<string> occupied, HashSet<string> reserved)
        {
            string extension = Path.GetExtension(requestedName);
            string baseName = Path.GetFileNameWithoutExtension(requestedName);
            for (int number = 0; number < int.MaxValue; number++)
            {
                string candidate = number == 0 ? baseName + extension : baseName + (number + 1) + extension;
                if (!occupied.Contains(candidate) && !reserved.Contains(candidate))
                    return candidate;
            }

            throw new IOException("Não foi encontrado nome disponível para o arquivo.");
        }

        private static void EmitLog(string details)
        {
            System.Diagnostics.Debug.WriteLine("[SCANNER-NOME-ARABE] " + details);
        }
    }
}
