# Single owner for isolated NuGet restores shared by bin/verify and tests/package-contents.sh.
# Keeps package restores private to <consumer_dir>/packages even when the caller sets NUGET_PACKAGES,
# so a same-version local pack (e.g. 11.0.0) never reads a stale cache or pollutes ~/.nuget/packages.

write_isolated_nuget_config() {
    local consumer_dir=$1 feed_dir=$2 mapping=""
    if compgen -G "$feed_dir/OpenSpecification.[0-9]*.nupkg" >/dev/null; then
        mapping=$'\n  <packageSourceMapping>\n    <packageSource key="feed">\n      <package pattern="OpenSpecification" />\n      <package pattern="OpenSpecification.*" />\n    </packageSource>\n    <packageSource key="nuget.org">\n      <package pattern="*" />\n    </packageSource>\n  </packageSourceMapping>'
    fi
    cat > "$consumer_dir/NuGet.config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config>
    <add key="globalPackagesFolder" value="packages" />
  </config>
  <packageSources>
    <clear />
    <add key="feed" value="$feed_dir" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>$mapping
</configuration>
EOF
}

isolated_nuget_packages_dir() {
    local consumer_dir=$1
    if [[ -f $consumer_dir/NuGet.config ]]; then
        printf '%s/packages\n' "$consumer_dir"
    fi
}

run_with_isolated_nuget() {
    local consumer_dir=$1 pkg_dir
    shift
    pkg_dir=$(isolated_nuget_packages_dir "$consumer_dir")
    if [[ -n $pkg_dir ]]; then
        NUGET_PACKAGES="$pkg_dir" "$@"
    else
        "$@"
    fi
}
