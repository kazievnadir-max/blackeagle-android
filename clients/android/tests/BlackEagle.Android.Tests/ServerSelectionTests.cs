using Xunit;

namespace BlackEagle.Android.Tests;

public class ServerSelectionTests
{
    /// <summary>Проверяет выбор по пингу, порядок при равенстве и резервный выбор без ICMP.</summary>
    [Fact]
    public void SelectsOneAvailableServer()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        Assert.Equal(b, ServerSelection.Pick([(a, null), (b, 15), (c, 15)], c).Id);
        Assert.Equal(c, ServerSelection.Pick([(a, 35), (c, 0)], a).Id);
        Assert.Equal(b, ServerSelection.Pick([(a, null), (b, null)], b).Id);
        Assert.Equal(a, ServerSelection.Pick([(a, null), (b, null)], c).Id);
        Assert.Throws<InvalidOperationException>(() => ServerSelection.Pick([], a));
    }
}
