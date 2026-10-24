namespace HandheldCompanion.Managers;

internal readonly record struct ViiperDeviceHandle(uint BusId, uint DeviceId, ushort VendorId, ushort ProductId, long Token);