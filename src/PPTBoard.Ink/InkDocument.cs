namespace PPTBoard.Ink;

public sealed class InkDocument
{
    private readonly List<InkPage> _pages = [new InkPage(1)];
    private int _current;

    public IReadOnlyList<InkPage> Pages => _pages;
    public int CurrentIndex => _current;
    public int PageCount => _pages.Count;
    public InkPage CurrentPage => _pages[_current];

    public InkPage AddPage()
    {
        var page = new InkPage(_pages.Count + 1);
        _pages.Add(page);
        _current = _pages.Count - 1;
        Reindex();
        return page;
    }

    public bool SelectPage(int index)
    {
        if (index < 0 || index >= _pages.Count)
            return false;

        _current = index;
        return true;
    }

    public bool DeletePage(int index)
    {
        if (index < 0 || index >= _pages.Count)
            return false;

        if (_pages.Count == 1)
        {
            _pages[0] = new InkPage(1);
            _current = 0;
            Reindex();
            return true;
        }

        _pages.RemoveAt(index);
        if (index < _current)
            _current--;
        else if (_current >= _pages.Count)
            _current = _pages.Count - 1;

        Reindex();
        return true;
    }

    public void ResetAll()
    {
        _pages.Clear();
        _pages.Add(new InkPage(1));
        _current = 0;
        Reindex();
    }

    private void Reindex()
    {
        for (int i = 0; i < _pages.Count; i++)
            _pages[i].PageNumber = i + 1;
    }
}
