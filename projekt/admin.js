const search = document.getElementById('admin-search');

search?.addEventListener('input', () => {
  const query = search.value.trim().toLocaleLowerCase();
  document.querySelectorAll('#reservations tbody tr, #cars tbody tr').forEach(row => {
    row.hidden = query.length > 0 && !row.textContent.toLocaleLowerCase().includes(query);
  });
});
