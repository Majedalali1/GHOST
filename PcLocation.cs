namespace GameHUD;

/// <summary>
/// Where Windows says this PC is (from the Wi-Fi networks around it, so a VPN doesn't change it). Windows asks the user the first time,
/// and it's theirs to turn off in its privacy settings. Windows.Devices.Geolocation called directly: its library would add 25 MB.
/// </summary>
static unsafe class PcLocation
{
    static readonly Guid Statics = new("9a8e7571-2df5-4591-9f87-eb5fd894e9b7"), Locator = new("a9c3bf62-4524-4989-8aa9-de019d2e551f"), Activation = new("00000035-0000-0000-c000-000000000046"),
        Position = new("c18d0454-7d41-4ff7-a957-9dffb4ef7f5b"), Coordinate = new("ee21a3aa-976a-4c70-803d-083ea55bcbc4"), AsyncInfo = new("00000036-0000-0000-c000-000000000046");
    const string Class = "Windows.Devices.Geolocation.Geolocator";

    /// <summary>Null when Windows doesn't know or isn't allowed to say. Waits: not on the UI thread.</summary>
    public static (double Lat, double Lng)? Read(CancellationToken ct)
    {
        nint f = 0, op = 0, made = 0, locator = 0, found = 0, position = 0, point = 0, where = 0, p;
        try
        {
            f = WindowTap.Factory(Class, Statics);
            Dx.Ok(((delegate* unmanaged<nint, nint*, int>)Dx.V(f)[6])(f, &p), "location"); // RequestAccessAsync
            op = p;
            int access;
            if (!Done(op, TimeSpan.FromSeconds(60), ct)) return null; // the user may be reading Windows' question
            Dx.Ok(((delegate* unmanaged<nint, int*, int>)Dx.V(op)[8])(op, &access), "location");
            if (access != 1) return null;
            Dx.Release(ref op); Dx.Release(ref f);

            f = WindowTap.Factory(Class, Activation);
            Dx.Ok(((delegate* unmanaged<nint, nint*, int>)Dx.V(f)[6])(f, &p), "location");
            made = p;
            locator = Dx.Query(made, Locator);
            if (locator == 0) return null;
            long age = TimeSpan.TicksPerHour, wait = 12 * TimeSpan.TicksPerSecond;
            Dx.Ok(((delegate* unmanaged<nint, long, long, nint*, int>)Dx.V(locator)[14])(locator, age, wait, &p), "location"); // GetGeopositionAsync
            op = p;
            if (!Done(op, TimeSpan.FromSeconds(15), ct)) return null;
            Dx.Ok(((delegate* unmanaged<nint, nint*, int>)Dx.V(op)[8])(op, &p), "location");
            found = p;
            position = Dx.Query(found, Position);
            Dx.Ok(((delegate* unmanaged<nint, nint*, int>)Dx.V(position)[6])(position, &p), "location");
            point = p;
            where = Dx.Query(point, Coordinate);
            double lat, lng, metres;
            Dx.Ok(((delegate* unmanaged<nint, double*, int>)Dx.V(where)[6])(where, &lat), "location");
            Dx.Ok(((delegate* unmanaged<nint, double*, int>)Dx.V(where)[7])(where, &lng), "location");
            Dx.Ok(((delegate* unmanaged<nint, double*, int>)Dx.V(where)[9])(where, &metres), "location");
            return metres < 50_000 ? (lat, lng) : null; // wider than that it's only a guess from the connection
        }
        catch { return null; }
        finally { foreach (nint x in new[] { where, point, position, found, op, locator, made, f }) { nint y = x; Dx.Release(ref y); } }
    }

    static bool Done(nint op, TimeSpan wait, CancellationToken ct)
    {
        nint info = Dx.Query(op, AsyncInfo);
        if (info == 0) return false;
        try
        {
            int status = 0;
            for (long end = Environment.TickCount64 + (long)wait.TotalMilliseconds; Environment.TickCount64 < end && !ct.IsCancellationRequested; Thread.Sleep(50))
                if (((delegate* unmanaged<nint, int*, int>)Dx.V(info)[7])(info, &status) < 0 || status != 0) return status == 1;
            ((delegate* unmanaged<nint, int>)Dx.V(info)[9])(info); // cancel
            return false;
        }
        finally { Dx.Release(ref info); }
    }
}
