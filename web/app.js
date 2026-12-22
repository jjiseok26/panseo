const search = document.querySelector('#shortcut-search');
const rows = [...document.querySelectorAll('.shortcut')];
const status = document.querySelector('#search-status');
search.addEventListener('input', () => {
  const query = search.value.trim().toLocaleLowerCase().replace(/\s+/g, '');
  let count = 0;
  for (const row of rows) {
    row.hidden = !row.textContent.toLocaleLowerCase().replace(/\s+/g, '').includes(query);
    if (!row.hidden) count++;
  }
  status.hidden = !query;
  status.textContent = count ? `${count}개의 단축키를 찾았습니다.` : '일치하는 단축키가 없어요. 캡처, 판서, 펜 등으로 검색해 보세요.';
});
