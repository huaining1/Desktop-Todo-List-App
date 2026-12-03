using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using StickyTodo;

public class TodoParserTests
{
    private static int _failures = 0;

    public static int Main()
    {
        TestSingleParse();
        TestNumberedSemicolonList();
        TestChineseSemicolonAndParens();
        TestNoSeparatorBetweenNumberedItems();
        TestPreserveDecimalsAndVersions();
        TestNewlinesAndBullets();
        TestCommasBetweenNumberedItems();
        TestTimeNotSplit();
        TestChineseNumerals();
        TestStorageRoundTrip();
        TestEdgeDockDetectionAndPositions();
        TestEdgeDockTriggerZones();

        if (_failures > 0)
        {
            Console.Error.WriteLine("FAILED: " + _failures + " assertion(s) failed.");
            return 1;
        }

        Console.WriteLine("ALL TESTS PASSED.");
        return 0;
    }

    private static void TestSingleParse()
    {
        AssertEqual("  买牛奶  ", TodoParser.ParseSingle("  买牛奶  ") == "买牛奶", "ParseSingle trims whitespace");
        AssertEqual("", TodoParser.ParseSingle("   "), "ParseSingle empty returns empty");
    }

    private static void TestNumberedSemicolonList()
    {
        var result = TodoParser.ParseBatch("1、买牛奶;2、写周报;3、回复客户邮件");
        AssertListEqual(new[] { "买牛奶", "写周报", "回复客户邮件" }, result, "1、xxx;2、yyy");
    }

    private static void TestChineseSemicolonAndParens()
    {
        var result1 = TodoParser.ParseBatch("1. 买菜；2. 做饭；3. 洗碗");
        AssertListEqual(new[] { "买菜", "做饭", "洗碗" }, result1, "1. xxx；2. yyy");

        var result2 = TodoParser.ParseBatch("(1)开会 (2)写文档 （3）发邮件");
        AssertListEqual(new[] { "开会", "写文档", "发邮件" }, result2, "(1) (2) （3）");

        var result3 = TodoParser.ParseBatch("1) 第一项; 2) 第二项; 3）第三项");
        AssertListEqual(new[] { "第一项", "第二项", "第三项" }, result3, "1) 2) 3）");
    }

    private static void TestNoSeparatorBetweenNumberedItems()
    {
        var result = TodoParser.ParseBatch("1、买牛奶2、写周报3、取快递");
        AssertListEqual(new[] { "买牛奶", "写周报", "取快递" }, result, "No separator between numbered items");
    }

    private static void TestPreserveDecimalsAndVersions()
    {
        var result = TodoParser.ParseBatch("1、完成3.14版本测试;2、整理v2.0发布文档");
        AssertListEqual(new[] { "完成3.14版本测试", "整理v2.0发布文档" }, result, "Preserve 3.14 and v2.0");
    }

    private static void TestNewlinesAndBullets()
    {
        var result = TodoParser.ParseBatch("- 买牛奶\r\n* 写周报\n• 取快递\n□ 浇花");
        AssertListEqual(new[] { "买牛奶", "写周报", "取快递", "浇花" }, result, "Newlines and bullets");
    }

    private static void TestCommasBetweenNumberedItems()
    {
        var result = TodoParser.ParseBatch("1、买牛奶，顺便买面包，2、写周报，3、回电话");
        AssertListEqual(new[] { "买牛奶，顺便买面包", "写周报", "回电话" }, result, "Commas inside vs between numbered items");
    }

    private static void TestTimeNotSplit()
    {
        var result = TodoParser.ParseBatch("1、10:30参加评审会;2、14:00提交报告");
        AssertListEqual(new[] { "10:30参加评审会", "14:00提交报告" }, result, "Preserve timestamps like 10:30");
    }

    private static void TestChineseNumerals()
    {
        var result = TodoParser.ParseBatch("一、需求评审；二、接口联调；三、上线检查");
        AssertListEqual(new[] { "需求评审", "接口联调", "上线检查" }, result, "Chinese numerals");
    }

    private static void TestStorageRoundTrip()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "sticky_todo_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string tempFile = Path.Combine(tempDir, "sticky_todo_data.json");
        try
        {
            var storage = new StorageService(tempFile);

            // 1. Legacy flat Items migration test
            var legacyData = new AppData
            {
                Opacity = 0.72,
                TopMost = false,
                ThemeIndex = 2,
                Items = StorageService.ToDtoList(new[]
                {
                    new TodoItem("测试未完成", false),
                    new TodoItem("测试已完成", true)
                })
            };
            storage.Save(legacyData);
            var migrated = storage.Load();

            AssertEqual("Opacity", Math.Abs(migrated.Opacity - 0.72) < 0.001, "Storage Opacity round-trip");
            AssertEqual("TopMost", migrated.TopMost == false, "Storage TopMost round-trip");
            AssertEqual("ThemeIndex", migrated.ThemeIndex == 2, "Storage ThemeIndex round-trip");
            AssertEqual("MigratedGroups", migrated.Groups.Count == 1, "Legacy Items migrated into 1 group");
            AssertEqual("MigratedItemsCount", migrated.Groups[0].Items.Count == 2, "Migrated group item count");
            AssertEqual("Item0", migrated.Groups[0].Items[0].Text == "测试未完成" && !migrated.Groups[0].Items[0].IsCompleted, "Item 0 round-trip");
            AssertEqual("Item1", migrated.Groups[0].Items[1].Text == "测试已完成" && migrated.Groups[0].Items[1].IsCompleted, "Item 1 round-trip");

            // 2. Daily auto-backup file check
            string expectedBackup = Path.Combine(storage.BackupDirectory, "sticky_todo_backup_" + DateTime.Now.ToString("yyyy-MM-dd") + ".json");
            AssertEqual("DailyBackupCreated", File.Exists(expectedBackup), "Daily backup snapshot created");

            // 3. Multi-group separation + JSON/Text export + Import merge
            var day1 = new TodoGroup("2026-11-26");
            day1.Items.Add(new TodoItem("昨天任务A", true));
            day1.Items.Add(new TodoItem("昨天任务B", false));

            var day2 = new TodoGroup("2026-11-27");
            day2.Items.Add(new TodoItem("今天新任务", false));

            var multiData = new AppData
            {
                ActiveGroupId = day2.Id,
                Groups = StorageService.ToGroupDtoList(new[] { day2, day1 })
            };
            storage.Save(multiData);

            var loadedMulti = storage.Load();
            AssertEqual("MultiGroupCount", loadedMulti.Groups.Count == 2, "Multiple groups saved separately");
            AssertEqual("ActiveGroupPreserved", loadedMulti.ActiveGroupId == day2.Id, "ActiveGroupId preserved");

            string exportJsonPath = Path.Combine(tempDir, "export.json");
            string exportTxtPath = Path.Combine(tempDir, "export.txt");
            storage.ExportJsonBackup(exportJsonPath, multiData);
            storage.ExportTextArchive(exportTxtPath, new[] { day2, day1 });

            AssertEqual("ExportTxtHasDay1", File.ReadAllText(exportTxtPath).Contains("昨天任务A"), "Text archive includes old group");

            // Import into list that only has day2 -> should restore day1 without duplicating day2
            var targetList = new List<TodoGroup> { day2 };
            int restored = storage.ImportJsonBackup(exportJsonPath, targetList);
            AssertEqual("RestoredCount", restored == 1 && targetList.Count == 2, "Import restores missing old group without duplicating existing");

            // 4. Edit existing todo item and verify group summary + persistence
            day2.Items[0].Text = "今天修改后的新任务";
            day2.RefreshSummary();
            AssertEqual("EditedPreview", day2.PreviewText.Contains("今天修改后的新任务"), "Edited item updates group preview");

            // 5. Sub-items (downward branching): completion sync, text archive, and persistence
            var bigGoal = new TodoItem("项目上线准备");
            var sub1 = new TodoItem("整理接口文档");
            var sub2 = new TodoItem("联调测试环境");
            bigGoal.SubItems.Add(sub1);
            bigGoal.SubItems.Add(sub2);
            bigGoal.SyncCompletionFromChildren();
            AssertEqual("BranchProgress", bigGoal.SubProgressText == "0/2" && !bigGoal.IsCompleted, "Parent shows 0/2 before completion");

            sub1.IsCompleted = true;
            bigGoal.SyncCompletionFromChildren();
            AssertEqual("BranchPartial", bigGoal.SubProgressText == "1/2" && !bigGoal.IsCompleted, "Parent stays unchecked on 1/2");

            sub2.IsCompleted = true;
            bigGoal.SyncCompletionFromChildren();
            AssertEqual("BranchAllDone", bigGoal.SubProgressText == "2/2" && bigGoal.IsCompleted, "Parent auto-completes when all sub-items complete");

            sub2.IsCompleted = false;
            bigGoal.SyncCompletionFromChildren();
            AssertEqual("BranchUncheck", bigGoal.SubProgressText == "1/2" && !bigGoal.IsCompleted, "Parent auto-unchecks when sub-item unchecked");

            day2.Items.Add(bigGoal);
            day2.RefreshSummary();
            storage.Save(new AppData
            {
                ActiveGroupId = day2.Id,
                Groups = StorageService.ToGroupDtoList(new[] { day2, day1 })
            });
            var reloaded = storage.Load();
            AssertEqual("EditedPersisted", reloaded.Groups[0].Items[0].Text == "今天修改后的新任务", "Edited item persisted");
            AssertEqual("SubItemsPersisted", reloaded.Groups[0].Items[1].SubItems != null && reloaded.Groups[0].Items[1].SubItems.Count == 2, "Sub-items persisted");
            AssertEqual("SubItemStatePersisted", reloaded.Groups[0].Items[1].SubItems[0].IsCompleted && !reloaded.Groups[0].Items[1].SubItems[1].IsCompleted, "Sub-item completion state persisted");

            string branchTxtPath = Path.Combine(tempDir, "branch_export.txt");
            storage.ExportTextArchive(branchTxtPath, new[] { day2 });
            AssertEqual("BranchTxtExport", File.ReadAllText(branchTxtPath).Contains("    [✓] 整理接口文档"), "Text archive indents sub-items");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    private static void TestEdgeDockDetectionAndPositions()
    {
        var screen = new Rect(0, 0, 1920, 1080);
        var work = new Rect(0, 0, 1920, 1040);

        AssertEqual("CenterNone", EdgeDockController.DetectDockEdge(new Rect(500, 200, 350, 500), screen, 16) == DockEdge.None, "Center stays None");
        AssertEqual("SnapLeft", EdgeDockController.DetectDockEdge(new Rect(10, 200, 350, 500), screen, 16) == DockEdge.Left, "Near left docks Left");
        AssertEqual("HalfPastLeft", EdgeDockController.DetectDockEdge(new Rect(-175, 200, 350, 500), screen, 16) == DockEdge.Left, "Dragged half past left docks Left");
        AssertEqual("SnapRight", EdgeDockController.DetectDockEdge(new Rect(1560, 200, 350, 500), screen, 16) == DockEdge.Right, "Near right docks Right");
        AssertEqual("SnapTop", EdgeDockController.DetectDockEdge(new Rect(600, -40, 350, 500), screen, 16) == DockEdge.Top, "Dragged past top docks Top");

        var expRight = EdgeDockController.GetExpandedPosition(DockEdge.Right, new Rect(1560, 200, 350, 500), screen, work);
        AssertEqual("ExpRightX", Math.Abs(expRight.X - 1570) < 0.01, "Expanded right X = 1920 - 350");

        var hidLeft = EdgeDockController.GetHiddenPosition(DockEdge.Left, new Rect(0, 200, 350, 500), screen, 8);
        AssertEqual("HidLeftX", Math.Abs(hidLeft.X - (-342)) < 0.01, "Hidden left leaves 8px peek");

        var hidRight = EdgeDockController.GetHiddenPosition(DockEdge.Right, new Rect(1570, 200, 350, 500), screen, 8);
        AssertEqual("HidRightX", Math.Abs(hidRight.X - 1912) < 0.01, "Hidden right leaves 8px peek");

        var hidTop = EdgeDockController.GetHiddenPosition(DockEdge.Top, new Rect(500, 0, 350, 500), screen, 8);
        AssertEqual("HidTopY", Math.Abs(hidTop.Y - (-492)) < 0.01, "Hidden top leaves 8px peek");
    }

    private static void TestEdgeDockTriggerZones()
    {
        var screen = new Rect(0, 0, 1920, 1080);

        // Hidden at right edge (1912..1920 peeking out vertically 200..700)
        var hiddenRightRect = new Rect(1912, 200, 350, 500);
        AssertEqual("HoverHiddenRightEdge", EdgeDockController.IsCursorInTriggerZone(DockEdge.Right, true, new Point(1918, 350), hiddenRightRect, screen, 8), "Cursor on right peeking strip slides out");
        AssertEqual("OutsideHiddenRightEdgeY", !EdgeDockController.IsCursorInTriggerZone(DockEdge.Right, true, new Point(1918, 50), hiddenRightRect, screen, 8), "Cursor above span does not slide out");
        AssertEqual("OutsideHiddenRightEdgeX", !EdgeDockController.IsCursorInTriggerZone(DockEdge.Right, true, new Point(1880, 350), hiddenRightRect, screen, 8), "Cursor away from edge does not slide out");

        // Expanded at right edge (1570..1920)
        var expandedRightRect = new Rect(1570, 200, 350, 500);
        AssertEqual("CursorInsideExpanded", EdgeDockController.IsCursorInTriggerZone(DockEdge.Right, false, new Point(1700, 400), expandedRightRect, screen, 8), "Cursor inside keeps expanded");
        AssertEqual("CursorLeftExpanded", !EdgeDockController.IsCursorInTriggerZone(DockEdge.Right, false, new Point(1500, 400), expandedRightRect, screen, 8), "Cursor outside triggers hide");
    }

    private static void AssertEqual(string expected, string actual, string name)
    {
        if (expected != actual)
        {
            _failures++;
            Console.Error.WriteLine("[FAIL] " + name + ": expected '" + expected + "', got '" + actual + "'");
        }
    }

    private static void AssertEqual(string label, bool condition, string name)
    {
        if (!condition)
        {
            _failures++;
            Console.Error.WriteLine("[FAIL] " + name + " (" + label + ")");
        }
    }

    private static void AssertListEqual(string[] expected, List<string> actual, string name)
    {
        if (expected.Length != actual.Count)
        {
            _failures++;
            Console.Error.WriteLine("[FAIL] " + name + ": expected count " + expected.Length + ", got " + actual.Count + " -> [" + string.Join(" | ", actual.ToArray()) + "]");
            return;
        }

        for (int i = 0; i < expected.Length; i++)
        {
            if (expected[i] != actual[i])
            {
                _failures++;
                Console.Error.WriteLine("[FAIL] " + name + " at index " + i + ": expected '" + expected[i] + "', got '" + actual[i] + "'");
            }
        }
    }
}
