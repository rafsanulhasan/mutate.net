class MutateDashboard < Formula
  desc "Dashboard that keeps and charts mutate.net mutation testing reports"
  homepage "https://github.com/rafsanulhasan/mutate.net"
  version "@VERSION@"
  license "MIT"

  on_macos do
    depends_on macos: :sequoia # .NET 11 needs it

    on_arm do
      url "@URL@/mutate-dashboard-@VERSION@-osx-arm64.tar.gz"
      sha256 "@SHA_mutate-dashboard_osx-arm64@"
    end
    on_intel do
      url "@URL@/mutate-dashboard-@VERSION@-osx-x64.tar.gz"
      sha256 "@SHA_mutate-dashboard_osx-x64@"
    end
  end
  on_linux do
    on_arm do
      url "@URL@/mutate-dashboard-@VERSION@-linux-arm64.tar.gz"
      sha256 "@SHA_mutate-dashboard_linux-arm64@"
    end
    on_intel do
      url "@URL@/mutate-dashboard-@VERSION@-linux-x64.tar.gz"
      sha256 "@SHA_mutate-dashboard_linux-x64@"
    end
  end

  def install
    libexec.install Dir["*"]
    bin.install_symlink libexec/"mutate-dashboard"
    (var/"mutate-dashboard").mkpath
  end

  # Homebrew runs the service as the user who starts it, so it does not use 'mutate-dashboard service install',
  # which registers one for the whole machine.
  service do
    run opt_bin/"mutate-dashboard"
    environment_variables ASPNETCORE_URLS:     "http://localhost:5080",
                          Dashboard__Database: var/"mutate-dashboard/dashboard.db"
    keep_alive true
    working_dir var/"mutate-dashboard"
    log_path var/"log/mutate-dashboard.log"
    error_log_path var/"log/mutate-dashboard.log"
  end

  test do
    assert_path_exists libexec/"mutate-dashboard"
  end
end
