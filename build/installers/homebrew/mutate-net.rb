class MutateNet < Formula
  desc "Fast mutation testing for C#, F#, JavaScript/TypeScript, Rust, Go and Python"
  homepage "https://github.com/rafsanulhasan/mutate.net"
  version "@VERSION@"
  license "MIT"

  option "without-csharp", "Leave out C# (and F#, which uses it)"
  option "without-fsharp", "Leave out F#"
  option "without-js", "Leave out JavaScript and TypeScript"
  option "without-rust", "Leave out Rust"
  option "without-go", "Leave out Go"
  option "without-python", "Leave out Python"

  on_macos do
    depends_on macos: :sequoia # .NET 11 needs it

    on_arm do
      url "@URL@/mutate-net-@VERSION@-osx-arm64.tar.gz"
      sha256 "@SHA_mutate-net_osx-arm64@"
    end
    on_intel do
      url "@URL@/mutate-net-@VERSION@-osx-x64.tar.gz"
      sha256 "@SHA_mutate-net_osx-x64@"
    end
  end
  on_linux do
    on_arm do
      url "@URL@/mutate-net-@VERSION@-linux-arm64.tar.gz"
      sha256 "@SHA_mutate-net_linux-arm64@"
    end
    on_intel do
      url "@URL@/mutate-net-@VERSION@-linux-x64.tar.gz"
      sha256 "@SHA_mutate-net_linux-x64@"
    end
  end

  def install
    leave_out = %w[csharp fsharp js rust go python].select { |part| build.without? part }
    leave_out |= ["fsharp"] if leave_out.include?("csharp")
    files = {
      "csharp" => %w[
        Microsoft.CodeAnalysis.* Microsoft.Build.* Microsoft.NET.StringTools.dll
        Mono.Cecil.* Humanizer.dll BuildHost-*
      ],
      "fsharp" => %w[FSharp.*],
    }
    leave_out.each do |part|
      rm_r Dir[*files.fetch(part, [part]), "components/#{part}"]
    end
    (buildpath/"components/core").atomic_write <<~EOS
      Add it: brew reinstall mutate-net without the --without-{0} option.
    EOS

    libexec.install Dir["*"]
    bin.install_symlink libexec/"mutate"
  end

  test do
    assert_match version.to_s, shell_output("#{bin}/mutate --version")
  end
end
