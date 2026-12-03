const body = document.body;
const originalHeader = body.querySelector(':scope > header');
const originalScripts = [...body.querySelectorAll(':scope > script')];
const contentNodes = [...body.childNodes].filter(node => node !== originalHeader && !originalScripts.includes(node));

async function getSession() {
  try {
    const response = await fetch('/api/session', { credentials: 'same-origin' });
    return response.ok ? await response.json() : null;
  } catch {
    return null;
  }
}

function navLink(href, icon, text, currentPath) {
  const link = document.createElement('a');
  link.className = 'side-link';
  link.href = href;
  link.innerHTML = `<span class="nav-icon">${icon}</span>${text}`;
  const target = new URL(href, window.location.origin).pathname.toLowerCase();
  if (target === currentPath || (target === '/rentacar.html' && currentPath === '/')) link.classList.add('active');
  return link;
}

(async () => {
  const session = await getSession();
  const currentPath = window.location.pathname.toLowerCase();
  const sidebar = document.createElement('aside');
  sidebar.className = 'site-sidebar';
  const brand = document.createElement('a');
  brand.className = 'site-brand';
  brand.href = session?.isAdmin ? '/' : '/rentAcar.html';
  brand.innerHTML = '<span class="site-brand-mark">B</span><span>BLY <small>RENT A CAR</small></span>';
  sidebar.append(brand);

  const label = document.createElement('p');
  label.className = 'site-side-label';
  label.textContent = 'MENUJA KRYESORE';
  sidebar.append(label);
  const menu = document.createElement('nav');
  menu.className = 'site-side-nav';
  menu.setAttribute('aria-label', 'Navigimi kryesor');

  menu.append(navLink('/rentAcar.html', '&#9638;', 'Ballina', currentPath));
  if (!session?.isAdmin) menu.append(navLink('/zgjidhMakinen.html', '&#9645;', 'Zgjidh makinën', currentPath));
  menu.append(navLink('/kushtet.html', '&#9633;', 'Kushtet e qirasë', currentPath));
  menu.append(navLink('/rrethNesh.html', '&#8505;', 'Rreth nesh', currentPath));
  if (!session?.isAdmin) menu.append(navLink('/kontakt.html', '&#9993;', 'Kontakt', currentPath));
  if (session?.isAdmin) menu.append(navLink('/admin', '&#10010;', 'Shto veturë', currentPath));
  sidebar.append(menu);

  const footer = document.createElement('div');
  footer.className = 'site-sidebar-footer';
  footer.innerHTML = '<span class="site-live-dot"></span>Sistemi &euml;sht&euml; aktiv<small>BLY Rent a Car</small>';
  sidebar.append(footer);

  const workspace = document.createElement('div');
  workspace.className = 'site-workspace';
  const topbar = document.createElement('header');
  topbar.className = 'site-topbar';
  topbar.innerHTML = `
    <label class="site-search"><span aria-hidden="true">&#128269;</span><input id="site-search" type="search" placeholder="Kërko në këtë faqe..." aria-label="Kërko në faqe"></label>
    <div class="site-topbar-right">
      <span class="site-status"><span class="site-live-dot"></span>BLY Rent a Car</span>
      <span class="site-user" id="site-user" hidden><span class="site-avatar" id="site-avatar">B</span><span><strong id="site-user-name"></strong><small id="site-user-role"></small></span></span>
      <nav class="site-account-nav" aria-label="Llogaria">
        <a href="/login.html">Hyr</a><a class="account-register" href="/regjistrohu.html">Regjistrohu</a>
      </nav>
    </div>`;
  const content = document.createElement('div');
  content.className = 'site-page-content';
  contentNodes.forEach(node => content.append(node));
  workspace.append(topbar, content);
  body.classList.add('site-shell-body');
  body.replaceChildren(sidebar, workspace, ...originalScripts);

  if (session?.authenticated) {
    const user = document.getElementById('site-user');
    user.hidden = false;
    document.getElementById('site-user-name').textContent = session.name || 'P\u00ebrdorues';
    document.getElementById('site-user-role').textContent = session.isAdmin ? 'Administrator' : 'Klient';
    document.getElementById('site-avatar').textContent = (session.name || 'B').slice(0, 1).toLocaleUpperCase();
  } else {
    topbar.querySelector('.site-status').hidden = true;
  }

  const accountNav = topbar.querySelector('.site-account-nav');
  if (session?.authenticated) {
    accountNav.replaceChildren();
    const logout = document.createElement('a');
    logout.href = '/logout';
    logout.className = 'account-logout';
    logout.textContent = 'Dil';
    accountNav.append(logout);
  }

  const search = document.getElementById('site-search');
  search.addEventListener('input', () => {
    const query = search.value.trim().toLocaleLowerCase();
    document.querySelectorAll('.kerr, .kushte-kartela, .pika-artikull, .kontakt-kartela').forEach(item => {
      item.hidden = query.length > 0 && !item.textContent.toLocaleLowerCase().includes(query);
    });
  });
})();
