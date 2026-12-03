using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace StickyTodo
{
    public class StorageService
    {
        private readonly string _filePath;
        private readonly JavaScriptSerializer _serializer;

        public StorageService() : this(GetDefaultDataPath())
        {
        }

        public StorageService(string filePath)
        {
            _filePath = filePath;
            _serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        }

        public string FilePath
        {
            get { return _filePath; }
        }

        public string BackupDirectory
        {
            get
            {
                string dir = Path.GetDirectoryName(_filePath);
                return Path.Combine(string.IsNullOrEmpty(dir) ? "." : dir, "backups");
            }
        }

        public static string GetDefaultDataPath()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string portablePath = Path.Combine(exeDir, "sticky_todo_data.json");

            try
            {
                string probe = Path.Combine(exeDir, ".write_test_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return portablePath;
            }
            catch
            {
                string appData = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "StickyTodo");
                Directory.CreateDirectory(appData);
                return Path.Combine(appData, "sticky_todo_data.json");
            }
        }

        public AppData Load()
        {
            try
            {
                if (!File.Exists(_filePath))
                {
                    return EnsureDefaultGroup(new AppData());
                }

                string json = File.ReadAllText(_filePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return EnsureDefaultGroup(new AppData());
                }

                AppData data = _serializer.Deserialize<AppData>(json);
                if (data == null)
                {
                    return EnsureDefaultGroup(new AppData());
                }

                if (data.Items == null) data.Items = new List<TodoItemDto>();
                if (data.Groups == null) data.Groups = new List<TodoGroupDto>();

                if (data.Opacity < 0.2 || data.Opacity > 1.0)
                {
                    data.Opacity = 0.95;
                }

                if (data.WindowWidth < 260) data.WindowWidth = 360;
                if (data.WindowHeight < 300) data.WindowHeight = 530;

                return EnsureDefaultGroup(data);
            }
            catch
            {
                return EnsureDefaultGroup(new AppData());
            }
        }

        private static AppData EnsureDefaultGroup(AppData data)
        {
            if (data.Groups == null)
            {
                data.Groups = new List<TodoGroupDto>();
            }

            if (data.Groups.Count == 0)
            {
                var migratedGroup = new TodoGroupDto
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Name = DateTime.Now.ToString("yyyy-MM-dd"),
                    CreatedAt = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
                    Items = data.Items != null ? new List<TodoItemDto>(data.Items) : new List<TodoItemDto>()
                };
                data.Groups.Add(migratedGroup);
                data.ActiveGroupId = migratedGroup.Id;
                data.Items = new List<TodoItemDto>();
            }
            else if (string.IsNullOrEmpty(data.ActiveGroupId) ||
                     !data.Groups.Any(g => g != null && g.Id == data.ActiveGroupId))
            {
                var first = data.Groups.FirstOrDefault(g => g != null);
                if (first != null)
                {
                    data.ActiveGroupId = first.Id;
                }
            }

            return data;
        }

        public void Save(AppData data)
        {
            try
            {
                string dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = _serializer.Serialize(data);
                File.WriteAllText(_filePath, json, Encoding.UTF8);

                SaveDailyBackupSnapshot(json);
            }
            catch
            {
                // Ignore transient IO failures so UI never crashes on background save.
            }
        }

        private void SaveDailyBackupSnapshot(string json)
        {
            try
            {
                string backupDir = BackupDirectory;
                if (!Directory.Exists(backupDir))
                {
                    Directory.CreateDirectory(backupDir);
                }

                string todayFile = Path.Combine(
                    backupDir,
                    "sticky_todo_backup_" + DateTime.Now.ToString("yyyy-MM-dd") + ".json");
                File.WriteAllText(todayFile, json, Encoding.UTF8);

                // Keep up to 60 most recent daily snapshots.
                var files = new DirectoryInfo(backupDir)
                    .GetFiles("sticky_todo_backup_*.json")
                    .OrderByDescending(f => f.Name)
                    .Skip(60);
                foreach (var oldFile in files)
                {
                    oldFile.Delete();
                }
            }
            catch
            {
                // Ignore backup snapshot failures.
            }
        }

        public void ExportJsonBackup(string targetPath, AppData data)
        {
            string json = _serializer.Serialize(data);
            File.WriteAllText(targetPath, json, Encoding.UTF8);
        }

        public void ExportTextArchive(string targetPath, IEnumerable<TodoGroup> groups)
        {
            var sb = new StringBuilder();
            sb.AppendLine("便签待办 - 历史分组存档");
            sb.AppendLine("导出时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine(new string('=', 40));
            sb.AppendLine();

            foreach (var group in groups)
            {
                if (group == null) continue;
                sb.AppendLine(string.Format("【{0}】 ({1} | {2})", group.Name, group.CreatedAtText, group.StatsText));
                if (group.Items == null || group.Items.Count == 0)
                {
                    sb.AppendLine("  (暂无待办)");
                }
                else
                {
                    AppendItemsToTextArchive(sb, group.Items, 1);
                }
                sb.AppendLine();
            }

            File.WriteAllText(targetPath, sb.ToString(), Encoding.UTF8);
        }

        private static void AppendItemsToTextArchive(StringBuilder sb, IEnumerable<TodoItem> items, int indentLevel)
        {
            if (items == null) return;
            string indent = new string(' ', indentLevel * 2);
            foreach (var item in items)
            {
                if (item == null) continue;
                string mark = item.IsCompleted ? "[✓]" : "[ ]";
                sb.AppendLine(string.Format("{0}{1} {2}", indent, mark, item.Text));
                if (item.SubItems != null && item.SubItems.Count > 0)
                {
                    AppendItemsToTextArchive(sb, item.SubItems, indentLevel + 1);
                }
            }
        }

        public int ImportJsonBackup(string sourcePath, IList<TodoGroup> targetGroups)
        {
            string json = File.ReadAllText(sourcePath, Encoding.UTF8);
            AppData imported = _serializer.Deserialize<AppData>(json);
            if (imported == null)
            {
                return 0;
            }

            EnsureDefaultGroup(imported);
            List<TodoGroup> parsedGroups = ToGroupList(imported.Groups);
            int importedCount = 0;

            foreach (var incoming in parsedGroups)
            {
                if (incoming == null) continue;
                // Skip completely empty auto-created placeholder if real groups exist.
                if (parsedGroups.Count == 1 && incoming.Items.Count == 0 && targetGroups.Count > 0)
                {
                    continue;
                }

                var existing = targetGroups.FirstOrDefault(g => g.Id == incoming.Id);
                if (existing == null)
                {
                    targetGroups.Add(incoming);
                    importedCount++;
                }
                else if (!AreGroupsEquivalent(existing, incoming))
                {
                    // Preserve both local and backed-up versions without overwriting.
                    incoming.Id = Guid.NewGuid().ToString("N");
                    incoming.Name = incoming.Name + " (恢复)";
                    targetGroups.Add(incoming);
                    importedCount++;
                }
            }

            return importedCount;
        }

        private static bool AreGroupsEquivalent(TodoGroup a, TodoGroup b)
        {
            if (a.Name != b.Name) return false;
            return AreItemsEquivalent(a.Items, b.Items);
        }

        private static bool AreItemsEquivalent(IList<TodoItem> a, IList<TodoItem> b)
        {
            int countA = a != null ? a.Count : 0;
            int countB = b != null ? b.Count : 0;
            if (countA != countB) return false;

            for (int i = 0; i < countA; i++)
            {
                if (a[i].Text != b[i].Text || a[i].IsCompleted != b[i].IsCompleted)
                {
                    return false;
                }
                if (!AreItemsEquivalent(a[i].SubItems, b[i].SubItems))
                {
                    return false;
                }
            }
            return true;
        }

        public static List<TodoGroup> ToGroupList(List<TodoGroupDto> dtos)
        {
            var groups = new List<TodoGroup>();
            if (dtos == null) return groups;

            foreach (var dto in dtos)
            {
                if (dto == null) continue;
                DateTime createdAt;
                if (!DateTime.TryParse(dto.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out createdAt))
                {
                    createdAt = DateTime.Now;
                }

                var group = new TodoGroup
                {
                    Id = string.IsNullOrEmpty(dto.Id) ? Guid.NewGuid().ToString("N") : dto.Id,
                    Name = string.IsNullOrWhiteSpace(dto.Name) ? createdAt.ToString("yyyy-MM-dd") : dto.Name,
                    CreatedAt = createdAt,
                    Items = new ObservableCollection<TodoItem>(ToModelList(dto.Items))
                };
                groups.Add(group);
            }

            return groups;
        }

        public static List<TodoGroupDto> ToGroupDtoList(IEnumerable<TodoGroup> groups)
        {
            var dtos = new List<TodoGroupDto>();
            if (groups == null) return dtos;

            foreach (var group in groups)
            {
                if (group == null) continue;
                dtos.Add(new TodoGroupDto
                {
                    Id = group.Id,
                    Name = group.Name,
                    CreatedAt = group.CreatedAt.ToString("o", CultureInfo.InvariantCulture),
                    Items = ToDtoList(group.Items)
                });
            }

            return dtos;
        }

        public static List<TodoItem> ToModelList(List<TodoItemDto> dtos)
        {
            var items = new List<TodoItem>();
            if (dtos == null) return items;

            foreach (var dto in dtos)
            {
                if (dto == null || string.IsNullOrWhiteSpace(dto.Text)) continue;

                DateTime createdAt;
                if (!DateTime.TryParse(dto.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out createdAt))
                {
                    createdAt = DateTime.Now;
                }

                var item = new TodoItem
                {
                    Id = string.IsNullOrEmpty(dto.Id) ? Guid.NewGuid().ToString("N") : dto.Id,
                    Text = dto.Text,
                    IsCompleted = dto.IsCompleted,
                    CreatedAt = createdAt,
                    SubItems = new ObservableCollection<TodoItem>(ToModelList(dto.SubItems))
                };
                items.Add(item);
            }

            return items;
        }

        public static List<TodoItemDto> ToDtoList(IEnumerable<TodoItem> items)
        {
            var dtos = new List<TodoItemDto>();
            if (items == null) return dtos;

            foreach (var item in items)
            {
                if (item == null) continue;
                dtos.Add(new TodoItemDto
                {
                    Id = item.Id,
                    Text = item.Text,
                    IsCompleted = item.IsCompleted,
                    CreatedAt = item.CreatedAt.ToString("o", CultureInfo.InvariantCulture),
                    SubItems = (item.SubItems != null && item.SubItems.Count > 0)
                        ? ToDtoList(item.SubItems)
                        : null
                });
            }

            return dtos;
        }
    }
}
