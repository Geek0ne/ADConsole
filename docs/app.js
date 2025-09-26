(function () {
    var REPO = 'Geek0ne/ADConsole';
    var CACHE_KEY = 'adconsole-latest-release';
    var CACHE_TTL = 30 * 60 * 1000;

    function applyRelease(tag) {
        if (!tag) return;
        var versions = document.querySelectorAll('[data-latest-version]');
        for (var i = 0; i < versions.length; i++) {
            versions[i].textContent = tag;
        }

        var releaseLink = document.querySelector('[data-release-link]');
        if (releaseLink) {
            releaseLink.href = 'https://github.com/' + REPO + '/releases/tag/' + tag;
            releaseLink.textContent = '查看 ' + tag + ' 更新内容 →';
        }

        var zipLink = document.querySelector('[data-zip-link]');
        if (zipLink) {
            zipLink.href = 'https://github.com/' + REPO + '/releases/download/' + tag + '/ADConsole-' + tag + '-win-x64.zip';
        }
    }

    try {
        var cached = JSON.parse(sessionStorage.getItem(CACHE_KEY) || 'null');
        if (cached && cached.tag && Date.now() - cached.at < CACHE_TTL) {
            applyRelease(cached.tag);
            return;
        }
    } catch (e) {
        // 忽略隐私模式或存储不可用的异常，继续走网络请求
    }

    fetch('https://api.github.com/repos/' + REPO + '/releases/latest', {
        headers: { 'Accept': 'application/vnd.github+json' }
    }).then(function (response) {
        return response.ok ? response.json() : null;
    }).then(function (data) {
        if (!data || !data.tag_name) return;
        applyRelease(data.tag_name);
        try {
            sessionStorage.setItem(CACHE_KEY, JSON.stringify({ tag: data.tag_name, at: Date.now() }));
        } catch (e) {
            // 存储不可用时不影响页面展示
        }
    }).catch(function () {
        // 网络异常时保留页面上的静态版本信息
    });
})();
