namespace BlackEagle.Android;

internal static class ServerSelection
{
    /// <summary>Выбирает одну ноду по минимальной задержке, при равенстве сохраняет порядок каталога.</summary>
    internal static (Guid Id, long? Ping) Pick((Guid Id, long? Ping)[] samples, Guid last)
    {
        if (samples.Length == 0) throw new InvalidOperationException("Нет доступных серверов.");
        return samples.Where(s => s.Ping.HasValue).OrderBy(s => s.Ping)
            .FirstOrDefault(samples.FirstOrDefault(s => s.Id == last, samples[0]));
    }
}
