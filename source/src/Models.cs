using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace StickyTodo
{
    public class TodoItem : INotifyPropertyChanged
    {
        private string _id;
        private string _text;
        private bool _isCompleted;
        private DateTime _createdAt;
        private ObservableCollection<TodoItem> _subItems;
        private bool _isExpanded = true;
        private bool _isEditing;
        private string _editDraft;
        private bool _isAddingSubItem;
        private string _subItemDraft;

        public TodoItem()
        {
            _id = Guid.NewGuid().ToString("N");
            _createdAt = DateTime.Now;
            _subItems = new ObservableCollection<TodoItem>();
        }

        public TodoItem(string text, bool isCompleted = false) : this()
        {
            _text = text;
            _isCompleted = isCompleted;
        }

        public string Id
        {
            get { return _id; }
            set { _id = value; OnPropertyChanged("Id"); }
        }

        public string Text
        {
            get { return _text; }
            set { _text = value; OnPropertyChanged("Text"); }
        }

        public bool IsCompleted
        {
            get { return _isCompleted; }
            set { _isCompleted = value; OnPropertyChanged("IsCompleted"); }
        }

        public DateTime CreatedAt
        {
            get { return _createdAt; }
            set { _createdAt = value; OnPropertyChanged("CreatedAt"); }
        }

        public ObservableCollection<TodoItem> SubItems
        {
            get { return _subItems; }
            set
            {
                _subItems = value ?? new ObservableCollection<TodoItem>();
                RefreshSubSummary();
            }
        }

        public bool HasSubItems
        {
            get { return _subItems != null && _subItems.Count > 0; }
        }

        public int SubTotalCount
        {
            get { return _subItems != null ? _subItems.Count : 0; }
        }

        public int SubCompletedCount
        {
            get
            {
                if (_subItems == null) return 0;
                int count = 0;
                foreach (var sub in _subItems)
                {
                    if (sub.IsCompleted) count++;
                }
                return count;
            }
        }

        public string SubProgressText
        {
            get
            {
                return HasSubItems
                    ? string.Format("{0}/{1}", SubCompletedCount, SubTotalCount)
                    : string.Empty;
            }
        }

        public bool IsExpanded
        {
            get { return _isExpanded; }
            set
            {
                _isExpanded = value;
                OnPropertyChanged("IsExpanded");
                OnPropertyChanged("ExpandToggleIcon");
                OnPropertyChanged("ShowSubItemsArea");
            }
        }

        public string ExpandToggleIcon
        {
            get { return _isExpanded ? "▾" : "▸"; }
        }

        public bool ShowSubItemsArea
        {
            get { return HasSubItems && _isExpanded; }
        }

        public bool IsEditing
        {
            get { return _isEditing; }
            set { _isEditing = value; OnPropertyChanged("IsEditing"); }
        }

        public string EditDraft
        {
            get { return _editDraft; }
            set { _editDraft = value; OnPropertyChanged("EditDraft"); }
        }

        public bool IsAddingSubItem
        {
            get { return _isAddingSubItem; }
            set { _isAddingSubItem = value; OnPropertyChanged("IsAddingSubItem"); }
        }

        public string SubItemDraft
        {
            get { return _subItemDraft; }
            set { _subItemDraft = value; OnPropertyChanged("SubItemDraft"); }
        }

        public void RefreshSubSummary()
        {
            OnPropertyChanged("SubItems");
            OnPropertyChanged("HasSubItems");
            OnPropertyChanged("SubTotalCount");
            OnPropertyChanged("SubCompletedCount");
            OnPropertyChanged("SubProgressText");
            OnPropertyChanged("ShowSubItemsArea");
            OnPropertyChanged("ExpandToggleIcon");
        }

        public void SyncCompletionFromChildren()
        {
            if (_subItems != null && _subItems.Count > 0)
            {
                IsCompleted = _subItems.All(s => s.IsCompleted);
            }
            RefreshSubSummary();
        }

        public void PropagateCompletionToChildren()
        {
            if (_subItems == null || _subItems.Count == 0) return;
            foreach (var child in _subItems)
            {
                child.IsCompleted = _isCompleted;
                child.PropagateCompletionToChildren();
            }
            RefreshSubSummary();
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string propertyName)
        {
            var handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }
    }

    public class TodoGroup : INotifyPropertyChanged
    {
        private string _id;
        private string _name;
        private DateTime _createdAt;
        private ObservableCollection<TodoItem> _items;

        public TodoGroup()
        {
            _id = Guid.NewGuid().ToString("N");
            _createdAt = DateTime.Now;
            _items = new ObservableCollection<TodoItem>();
        }

        public TodoGroup(string name) : this()
        {
            _name = name;
        }

        public string Id
        {
            get { return _id; }
            set { _id = value; OnPropertyChanged("Id"); }
        }

        public string Name
        {
            get { return _name; }
            set
            {
                _name = value;
                OnPropertyChanged("Name");
                OnPropertyChanged("DisplayTitle");
            }
        }

        public DateTime CreatedAt
        {
            get { return _createdAt; }
            set
            {
                _createdAt = value;
                OnPropertyChanged("CreatedAt");
                OnPropertyChanged("CreatedAtText");
            }
        }

        public ObservableCollection<TodoItem> Items
        {
            get { return _items; }
            set
            {
                _items = value ?? new ObservableCollection<TodoItem>();
                RefreshSummary();
            }
        }

        public int TotalCount
        {
            get { return _items != null ? _items.Count : 0; }
        }

        public int CompletedCount
        {
            get
            {
                if (_items == null) return 0;
                int count = 0;
                foreach (var item in _items)
                {
                    if (item.IsCompleted) count++;
                }
                return count;
            }
        }

        public string DisplayTitle
        {
            get { return string.Format("{0} ({1}/{2})", _name, CompletedCount, TotalCount); }
        }

        public string StatsText
        {
            get { return string.Format("已完成 {0} / 共 {1} 项", CompletedCount, TotalCount); }
        }

        public string CreatedAtText
        {
            get { return _createdAt.ToString("yyyy-MM-dd HH:mm"); }
        }

        public string PreviewText
        {
            get
            {
                if (_items == null || _items.Count == 0) return "（暂无待办）";
                var parts = new List<string>();
                int limit = Math.Min(3, _items.Count);
                for (int i = 0; i < limit; i++)
                {
                    string mark = _items[i].IsCompleted ? "[✓]" : "[ ]";
                    string suffix = _items[i].HasSubItems ? "(" + _items[i].SubProgressText + ")" : string.Empty;
                    parts.Add(mark + " " + _items[i].Text + suffix);
                }
                if (_items.Count > limit)
                {
                    parts.Add("…等 " + _items.Count + " 项");
                }
                return string.Join(" · ", parts.ToArray());
            }
        }

        public void RefreshSummary()
        {
            OnPropertyChanged("TotalCount");
            OnPropertyChanged("CompletedCount");
            OnPropertyChanged("DisplayTitle");
            OnPropertyChanged("StatsText");
            OnPropertyChanged("PreviewText");
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string propertyName)
        {
            var handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }
    }

    public class AppData
    {
        public double Opacity { get; set; }
        public bool TopMost { get; set; }
        public int ThemeIndex { get; set; }
        public double WindowLeft { get; set; }
        public double WindowTop { get; set; }
        public double WindowWidth { get; set; }
        public double WindowHeight { get; set; }
        public int DockEdge { get; set; }
        public string ActiveGroupId { get; set; }
        public List<TodoGroupDto> Groups { get; set; }
        // Kept for backward compatibility when reading older data files.
        public List<TodoItemDto> Items { get; set; }

        public AppData()
        {
            Opacity = 0.95;
            TopMost = true;
            ThemeIndex = 0;
            WindowLeft = double.NaN;
            WindowTop = double.NaN;
            WindowWidth = 360;
            WindowHeight = 530;
            DockEdge = 0;
            ActiveGroupId = null;
            Groups = new List<TodoGroupDto>();
            Items = new List<TodoItemDto>();
        }
    }

    public class TodoGroupDto
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string CreatedAt { get; set; }
        public List<TodoItemDto> Items { get; set; }
    }

    public class TodoItemDto
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public bool IsCompleted { get; set; }
        public string CreatedAt { get; set; }
        public List<TodoItemDto> SubItems { get; set; }
    }

    public class NoteTheme
    {
        public string Name { get; set; }
        public string BackgroundHex { get; set; }
        public string HeaderHex { get; set; }
        public string BorderHex { get; set; }
        public string AccentHex { get; set; }
        public string CardHoverHex { get; set; }

        public static NoteTheme[] Presets = new NoteTheme[]
        {
            new NoteTheme
            {
                Name = "暖黄便签",
                BackgroundHex = "#FFF8D6",
                HeaderHex = "#F7EAAC",
                BorderHex = "#E4D383",
                AccentHex = "#D99B26",
                CardHoverHex = "#FFF2BA"
            },
            new NoteTheme
            {
                Name = "薄荷绿",
                BackgroundHex = "#E7F8EE",
                HeaderHex = "#CFF0DC",
                BorderHex = "#A7DEC0",
                AccentHex = "#2E9E66",
                CardHoverHex = "#D8F4E3"
            },
            new NoteTheme
            {
                Name = "天空蓝",
                BackgroundHex = "#E8F4FD",
                HeaderHex = "#CFE7FA",
                BorderHex = "#A7D0F2",
                AccentHex = "#2D82D4",
                CardHoverHex = "#D9ECFB"
            },
            new NoteTheme
            {
                Name = "樱花粉",
                BackgroundHex = "#FDECF2",
                HeaderHex = "#FAD4E2",
                BorderHex = "#EEB6CB",
                AccentHex = "#D45988",
                CardHoverHex = "#FBE0EA"
            },
            new NoteTheme
            {
                Name = "极简白",
                BackgroundHex = "#FAFAFA",
                HeaderHex = "#EFEFEF",
                BorderHex = "#D8D8D8",
                AccentHex = "#4A6FE3",
                CardHoverHex = "#F1F1F1"
            }
        };
    }
}
