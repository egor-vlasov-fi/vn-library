using Vortice.DXGI;
using var f = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
for (uint i = 0; f.EnumAdapters1(i, out var ad).Success; i++) { Console.WriteLine($"adapter {i}: {ad.Description1.Description}"); for (uint j = 0; ad.EnumOutputs(j, out var o).Success; j++) Console.WriteLine($"  {o.Description.DeviceName} {o.Description.DesktopCoordinates}"); }
