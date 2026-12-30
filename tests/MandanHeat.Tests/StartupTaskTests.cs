using MandanHeat.Services;
using Xunit;

namespace MandanHeat.Tests;

public class StartupTaskTests
{
    [Fact]
    public void Lee_el_programa_de_la_tarea()
    {
        const string xml = "<Task>\r\n<Actions Context=\"Author\">\r\n<Exec>\r\n<Command>C:\\Juegos &amp; más\\MandanHeat\\MandanHeat.exe</Command>\r\n<Arguments>--minimized</Arguments></Exec></Actions></Task>";
        Assert.Equal("C:\\Juegos & más\\MandanHeat\\MandanHeat.exe", StartupTask.Command(xml));
        Assert.Equal("C:\\a b\\x.exe", StartupTask.Command("<Command>\"C:\\a b\\x.exe\"</Command>"));
        Assert.Null(StartupTask.Command("ERROR: no existe"));
    }
}
