namespace EOkulStudio.Core.Review;

/// <summary>Sınırlı boyutlu önbellek (küçük resimler için): bellek fotoğraf sayısıyla büyümez.</summary>
public sealed class LruCache<TKey, TValue> where TKey : notnull
{
    private readonly int _capacity;
    private readonly Lock _gate = new();
    private readonly LinkedList<(TKey Key, TValue Value)> _order = new();
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>> _items;

    public LruCache(int capacity, IEqualityComparer<TKey>? comparer = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        _items = new Dictionary<TKey, LinkedListNode<(TKey, TValue)>>(comparer);
    }

    public int Count
    {
        get { lock (_gate) return _items.Count; }
    }

    public bool TryGet(TKey key, out TValue? value)
    {
        lock (_gate)
        {
            if (_items.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                value = node.Value.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    public void Set(TKey key, TValue value)
    {
        lock (_gate)
        {
            if (_items.Remove(key, out var old)) _order.Remove(old);
            _items[key] = _order.AddFirst((key, value));
            while (_items.Count > _capacity)
            {
                var last = _order.Last!;
                _order.RemoveLast();
                _items.Remove(last.Value.Key);
            }
        }
    }

    public void Remove(TKey key)
    {
        lock (_gate)
        {
            if (_items.Remove(key, out var node)) _order.Remove(node);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _items.Clear();
            _order.Clear();
        }
    }
}
