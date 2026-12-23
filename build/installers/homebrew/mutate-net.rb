class MutateNet < Formula
  # Each part that can be left out, with the part it needs.
  PARTS = {
@PARTS@
  }.freeze

  desc "Fast mutation testing for C#, F#, JavaScript/TypeScript, Rust, Go and Python"
  homepage "https://github.com/rafsanulhasan/mutate.net"
  version "@VERSION@"
  license "MIT"

@OPTIONS@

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
    leave_out = []
    PARTS.each do |part, needs|
      leave_out << part if build.without?(part) || leave_out.include?(needs)
    end
    files = {
      "csharp"             => %w[
        Microsoft.CodeAnalysis.* Microsoft.Build.* Microsoft.NET.StringTools.dll
        Mono.Cecil.* Humanizer.dll BuildHost-*
      ],
      "fsharp"             => %w[FSharp.*],
      "tool-suggest-tests" => %w[Anthropic.dll Microsoft.Extensions.AI.Abstractions.dll],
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
