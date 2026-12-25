using System;
class Clock {
    static void Main() {
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        Console.WriteLine("{\"text\":\""+DateTime.Now.ToString("HH':'mm':'ss")+"\"}");
    }
}
