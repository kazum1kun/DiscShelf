// Default tests are offline and operate exclusively on temporary files in ./work.
if (args is ["--catalog-ids"])
    Tests.CatalogIds();
else if (args is ["--catalog-guide"])
    Tests.CatalogGuide();
else if (args.Length == 2 && args[0] is "--catalog" or "--catalog-live")
    await Tests.CheckCatalog(args[1], args[0]=="--catalog-live");
else if (args.Length == 1 && args[0] == "--live-test")
    await Live.Run();
else if (args.Length == 1 && args[0] == "--explore-live")
    await Tests.ExploreLive();
else if (args.Length >= 1 && args[0] == "--explore-links")
    await Tests.ExploreLive(true,selected:args[1..]);
else if (args.Length == 1 && args[0] == "--explore-additions")
    await Tests.ExploreLive(true,true);
else if (args.Length == 1 && args[0] == "--explore-install-live")
    await Tests.ExploreInstallLive();
else if (args.Length == 1 && args[0] == "--explore-trisquel-live")
    await Tests.ExploreInstallLive("trisquel-trisquel-netinst");
else if (args.Length == 1 && args[0] == "--explore-mini-live")
    await Tests.ExploreInstallLive("ub-mini");
else if (args.Length == 1 && args[0] == "--fyde-vhd-live")
    await Tests.FixedVhdLive("fyde-iris");
else if (args.Length == 1 && args[0] == "--unraid-vhd-live")
    await Tests.FixedVhdLive("unraid");
else if (args.Length == 1 && args[0] == "--unraid-online-live")
    await Tests.FixedVhdLive("unraid-online");
else if (args.Length == 1 && args[0] == "--memtest-live")
    await Tests.MemTestLive();
else if (args.Length == 1 && args[0] == "--windows-live")
    await Tests.WindowsLive();
else if (args.Length == 1 && args[0] == "--windows-direct-live")
    await Tests.WindowsDirectLive();
else
    await Tests.Run();
