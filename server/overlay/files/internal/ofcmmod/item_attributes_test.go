package ofcmmod

import "testing"

func TestLoadContentPreservesItemNumbers(t *testing.T) {
	dir := t.TempDir()
	writePackageFile(t, dir, "mod.json", `{"id":"example.bay","version":"1.0.0","server":{"contentFiles":["items.json"]}}`)
	writePackageFile(t, dir, "items.json", `{"content":[
		{"id":"example.bay.float","kind":"item","systemId":"a","categoryId":28,"serverAttributes":{"mask":9007199254740993}},
		{"id":"example.bay.legacy","kind":"item","systemId":"b","categoryId":28,"serverAttributes":null}
	]}`)
	manifest, err := Load(dir)
	if err != nil {
		t.Fatal(err)
	}
	content, err := LoadContent(manifest)
	if err != nil {
		t.Fatal(err)
	}
	if len(content.Items) != 2 || string(content.Items[0].ServerAttributes) != `{"mask":9007199254740993}` ||
		string(content.Items[1].ServerAttributes) != "{}" {
		t.Fatalf("loaded items: %+v", content.Items)
	}
}
