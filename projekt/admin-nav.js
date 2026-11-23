fetch('/api/session', { credentials: 'same-origin' })
  .then(response => response.ok ? response.json() : null)
  .then(session => {
    if (!session?.authenticated) return;

    const nav = document.querySelector('header nav');
    if (!nav) return;

    if (session.isAdmin && !nav.querySelector('[data-admin-link]')) {
      const adminLink = document.createElement('a');
      adminLink.href = '/admin';
      adminLink.textContent = 'Shto veture';
      adminLink.dataset.adminLink = 'true';
      adminLink.className = 'buton';
      nav.append(adminLink);
    }

    if (!nav.querySelector('[data-logout-link]')) {
      const logoutLink = document.createElement('a');
      logoutLink.href = '/logout';
      logoutLink.textContent = 'Dil';
      logoutLink.dataset.logoutLink = 'true';
      logoutLink.className = 'buton';
      nav.append(logoutLink);
    }
  })
  .catch(() => {});
