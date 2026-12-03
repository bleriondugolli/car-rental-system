const carRows = document.getElementById('car-rows');
const searchInput = document.getElementById('car-search');
let fleet = [];

function renderCars(query = '') {
  const normalized = query.trim().toLocaleLowerCase();
  const visibleCars = fleet.filter(car =>
    `${car.brand} ${car.model} ${car.category} ${car.fuel}`.toLocaleLowerCase().includes(normalized));
  carRows.replaceChildren();

  if (visibleCars.length === 0) {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    cell.colSpan = 6;
    cell.className = 'empty-state';
    cell.textContent = fleet.length ? 'Nuk u gjet asnj\u00eb automjet me k\u00ebt\u00eb k\u00ebrkim.' : 'Nuk ka automjete n\u00eb flot\u00eb.';
    row.append(cell);
    carRows.append(row);
    return;
  }

  visibleCars.slice(0, 8).forEach(car => {
    const row = document.createElement('tr');
    const vehicle = document.createElement('td');
    const name = document.createElement('div');
    name.className = 'car-name';
    const image = document.createElement('img');
    image.className = 'car-thumb';
    image.src = `/${String(car.image).replace(/^\/+/, '')}`;
    image.alt = `${car.brand} ${car.model}`;
    const label = document.createElement('span');
    const title = document.createElement('strong');
    title.textContent = `${car.brand} ${car.model}`;
    const fuel = document.createElement('small');
    fuel.textContent = car.fuel;
    label.append(title, fuel);
    name.append(image, label);
    vehicle.append(name);

    const category = document.createElement('td');
    const badge = document.createElement('span');
    badge.className = 'category-tag';
    badge.textContent = car.category;
    category.append(badge);
    const yearSeats = document.createElement('td');
    yearSeats.textContent = `${car.year} \u00b7 ${car.seats} ul\u00ebse`;
    const transmission = document.createElement('td');
    transmission.textContent = car.transmission;
    const price = document.createElement('td');
    price.className = 'car-price';
    price.append(`${new Intl.NumberFormat('sq-AL', { minimumFractionDigits: 0, maximumFractionDigits: 2 }).format(car.dailyPrice)} \u20ac `);
    const unit = document.createElement('small');
    unit.textContent = '/ dit\u00eb';
    price.append(unit);
    const action = document.createElement('td');
    const reserve = document.createElement('a');
    reserve.className = 'book-link';
    reserve.href = '/zgjidhMakinen.html#rezervo';
    reserve.textContent = 'Rezervo';
    action.append(reserve);
    row.append(vehicle, category, yearSeats, transmission, price, action);
    carRows.append(row);
  });
}

fetch('/api/cars')
  .then(response => {
    if (!response.ok) throw new Error('Flota nuk u ngarkua.');
    return response.json();
  })
  .then(cars => {
    fleet = cars;
    document.getElementById('car-total').textContent = String(cars.length);
    document.getElementById('category-total').textContent = String(new Set(cars.map(car => car.category)).size);
    if (cars.length) {
      const minimum = Math.min(...cars.map(car => Number(car.dailyPrice)));
      const newest = Math.max(...cars.map(car => Number(car.year)));
      document.getElementById('starting-price').textContent = `${new Intl.NumberFormat('sq-AL', { maximumFractionDigits: 0 }).format(minimum)} \u20ac`;
      document.getElementById('newest-year').textContent = String(newest);
    }
    renderCars();
  })
  .catch(() => {
    carRows.innerHTML = '<tr><td colspan="6" class="empty-state">Flota nuk mund t\u00eb ngarkohet. Provo p\u00ebrs\u00ebri m\u00eb von\u00eb.</td></tr>';
  });

searchInput?.addEventListener('input', () => renderCars(searchInput.value));

fetch('/api/session', { credentials: 'same-origin' })
  .then(response => response.ok ? response.json() : null)
  .then(session => {
    if (!session?.name) return;
    document.getElementById('user-name').textContent = session.name;
    document.getElementById('user-avatar').textContent = session.name.slice(0, 1).toLocaleUpperCase();
    document.getElementById('user-role').textContent = session.isAdmin ? 'Administrator' : 'Klient';
  })
  .catch(() => {});
