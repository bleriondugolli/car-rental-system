fetch('/api/session', { credentials: 'same-origin' })
  .then(response => response.ok ? response.json() : null)
  .then(session => {
    if (!session?.authenticated) return;

    const nav = document.querySelector('header nav');
    if (!nav) return;

    document.querySelectorAll('nav a').forEach(link => {
      const path = new URL(link.href, window.location.href).pathname.toLowerCase();
      if (path === '/login.html' || path === '/regjistrohu.html') link.remove();
      if (session.isAdmin && path === '/zgjidhmakinen.html') link.remove();
      if (session.isAdmin && path === '/kontakt.html') link.remove();
    });

    if (!nav.querySelector('[data-logout-link]')) {
      const logoutLink = document.createElement('a');
      logoutLink.href = '/logout';
      logoutLink.textContent = 'Dil';
      logoutLink.dataset.logoutLink = 'true';
      logoutLink.className = 'buton nav-kompakt';
      nav.append(logoutLink);
    }
  })
  .catch(() => {});
